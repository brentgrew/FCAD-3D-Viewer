using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using FCAD3DViewer.Integration;

namespace FCAD3DViewer;

internal static class ViewerUpdater
{
    const string Origin = "https://fantasycad.com/updates/viewer/";
    const string Launcher = "FCAD_VIEWER_LAUNCHER";
    const string Exe = "FCAD3DViewer.exe";
    const string Handler = "FCAD3DViewer.ThumbnailHandler";
    static readonly string[] Files = [Exe, "glfw3.dll", "FCAD-Logo.ico", Handler+".dll",
        Handler+".comhost.dll", Handler+".runtimeconfig.json", Handler+".deps.json"];
    static readonly string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "FCAD3DViewer", "releases");
    internal static string StableExe => Environment.GetEnvironmentVariable(Launcher) ?? Environment.ProcessPath!;
    static long Current => long.TryParse(Path.GetFileName(Path.TrimEndingDirectorySeparator(
        AppContext.BaseDirectory)),out var id) && Environment.GetEnvironmentVariable(Launcher)!=null ? id : 0;
    record Envelope(byte[] Payload, byte[] Signature);
    internal record Release(long Version, string Sha256, Dictionary<string,string> Files);
    static readonly JsonSerializerOptions Json = new(){ PropertyNameCaseInsensitive=true };

    internal static Release Verify(byte[] bytes)
    {
        var signed = JsonSerializer.Deserialize<Envelope>(bytes,Json)!;
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus=Convert.FromBase64String(ViewerUpdateKey.Modulus), Exponent=[1,0,1] });
        if (!rsa.VerifyData(signed.Payload,signed.Signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("Invalid viewer update signature.");
        var release = JsonSerializer.Deserialize<Release>(signed.Payload,Json)!;
        if (release.Version < 10000000000000L || release.Version > 99999999999999L ||
            release.Files.Count!=Files.Length || !Files.All(release.Files.ContainsKey))
            throw new InvalidDataException("Invalid viewer release.");
        return release;
    }

    static Release Validate(string dir)
    {
        var release=Verify(File.ReadAllBytes(Path.Combine(dir,"release.json")));
        if (Directory.GetFiles(dir).Length!=Files.Length+1 || Directory.GetDirectories(dir).Length!=0)
            throw new InvalidDataException();
        foreach(var file in Files)
        {
            using var stream=File.OpenRead(Path.Combine(dir,file));
            if(Convert.ToHexString(SHA256.HashData(stream))!=release.Files[file])
                throw new InvalidDataException("Invalid viewer file.");
        }
        return release;
    }

    static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    static IEnumerable<string> Releases() => Directory.Exists(Root)
        ? Directory.EnumerateDirectories(Root).Where(d=>Path.GetFileName(d).Length==14 &&
            Path.GetFileName(d).All(char.IsAsciiDigit)).OrderDescending() : [];

    // Shortcuts and file associations always start the original installed executable.
    internal static bool Launch(string[] args)
    {
        if(Environment.GetEnvironmentVariable(Launcher)!=null || Elevated) return false;
        try
        {
            foreach(var dir in Releases())
            {
                try
                {
                    if(Validate(dir).Version.ToString()!=Path.GetFileName(dir)) continue;
                    var start=new ProcessStartInfo(Path.Combine(dir,Exe)){UseShellExecute=false};
                    start.Environment[Launcher]=Environment.ProcessPath!;
                    foreach(var arg in args) start.ArgumentList.Add(arg);
                    using var process=Process.Start(start);
                    if(process!=null) return true;
                }
                catch(Exception e){Trace.WriteLine(e.Message);}
            }
        }
        catch(Exception e){Trace.WriteLine(e.Message);}
        return false;
    }

    internal static void Install(string root, byte[] manifest, byte[] zip)
    {
        var release=Verify(manifest);
        if(Convert.ToHexString(SHA256.HashData(zip))!=release.Sha256) throw new InvalidDataException("Bundle mismatch.");
        var stage=Path.Combine(root,"pending-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            using var archive=new ZipArchive(new MemoryStream(zip),ZipArchiveMode.Read);
            if(archive.Entries.Count!=Files.Length) throw new InvalidDataException();
            foreach(var name in Files)
            {
                var entry=archive.GetEntry(name) ?? throw new InvalidDataException();
                if(entry.Length is <=0 or >67108864) throw new InvalidDataException();
                entry.ExtractToFile(Path.Combine(stage,name));
            }
            File.WriteAllBytes(Path.Combine(stage,"release.json"),manifest);
            Validate(stage);
            Directory.Move(stage,Path.Combine(root,release.Version.ToString()));
        }
        finally
        {
            if(Directory.Exists(stage)) Directory.Delete(stage,true);
        }
    }

    internal static async Task CheckAsync()
    {
        try
        {
            if(Elevated)return;
            if(Current>0)
            {
                try { WindowsFileAssociation.UpdateHandlerPaths(); }
                catch(Exception e){Trace.WriteLine(e.Message);}
                foreach(var old in Releases().Where(d=>long.Parse(Path.GetFileName(d))<Current).Skip(1))
                {
                    try
                    {
                        Validate(old);
                        foreach(var file in Files.Append("release.json")) File.Delete(Path.Combine(old,file));
                        Directory.Delete(old);
                    }
                    catch(Exception e){Trace.WriteLine(e.Message);}
                }
            }
            using var http = new HttpClient(new HttpClientHandler {AllowAutoRedirect=false})
                {Timeout=TimeSpan.FromSeconds(35),MaxResponseContentBufferSize=65536};
            http.DefaultRequestHeaders.CacheControl=new(){NoCache=true};
            var manifest=await http.GetByteArrayAsync(Origin+"version.json").ConfigureAwait(false);
            var release=Verify(manifest);
            if(release.Version<=Current) return;
            var target=Path.Combine(Root,release.Version.ToString());
            if(Directory.Exists(target))
            {
                try { if(Validate(target).Version==release.Version) return; }
                catch(Exception) { Directory.Move(target,target+".invalid-"+Guid.NewGuid().ToString("N")); }
            }
            if(Current==0 && Files.All(file=>{
                if(!File.Exists(Path.Combine(AppContext.BaseDirectory,file))) return false;
                using var stream=File.OpenRead(Path.Combine(AppContext.BaseDirectory,file));
                return Convert.ToHexString(SHA256.HashData(stream))==release.Files[file];
            })) return;
            using var download = new HttpClient(new HttpClientHandler {AllowAutoRedirect=false})
                {Timeout=TimeSpan.FromMinutes(2),MaxResponseContentBufferSize=64*1024*1024};
            var zip=await download.GetByteArrayAsync(Origin+"viewer-"+release.Version+".zip").ConfigureAwait(false);
            Install(Root,manifest,zip);
        }
        catch(Exception e){Trace.WriteLine("Viewer update: "+e.Message);}
    }
}
