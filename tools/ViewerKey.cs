// Publisher-only tool. Never distributed with the viewer.
using System.Security.Cryptography;
using System.Text;

const string keyName="FCAD3DViewer.PublicReleases.v1";
if (args.Length < 2 || args[0] is not ("backup" or "sign" or "test"))
    throw new ArgumentException("Expected backup <output>, sign <backup> <file> or test <scratch>.");
var testing=args[0]=="test";
string backup=Path.GetFullPath(args[1]);
var website=Path.GetFullPath("../FantasyCAD/website")+Path.DirectorySeparatorChar;
if(backup.StartsWith(website,StringComparison.OrdinalIgnoreCase) ||
   backup.StartsWith(Environment.CurrentDirectory+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
    throw new ArgumentException("Use a backup location outside the viewer and site.");
string password=testing?Convert.ToHexString(RandomNumberGenerator.GetBytes(32)):Prompt("Backup passphrase");
if(args[0]!="sign")
{
    if(!testing && (password.Length<16 || Prompt("Confirm passphrase")!=password))
        throw new ArgumentException("Use at least 16 characters and enter the same passphrase twice.");
    var options=new CngKeyCreationParameters {ExportPolicy=CngExportPolicies.AllowExport};
    using var key=testing ? CngKey.Create(CngAlgorithm.Rsa,null,options) : CngKey.Open(keyName);
    using var signer=new RSACng(key);
    var encrypted=signer.ExportEncryptedPkcs8PrivateKey(password,
        new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc,HashAlgorithmName.SHA256,600000));
    using var check=RSA.Create();
    check.ImportEncryptedPkcs8PrivateKey(password,encrypted,out _);
    if(!check.ExportSubjectPublicKeyInfo().SequenceEqual(signer.ExportSubjectPublicKeyInfo()))
        throw new CryptographicException("Backup verification failed.");
    using var file=new FileStream(backup,FileMode.CreateNew,FileAccess.Write);
    file.Write(encrypted);
    Console.WriteLine("Encrypted backup verified.");
}
else
{
    using var recovered=RSA.Create();
    recovered.ImportEncryptedPkcs8PrivateKey(password,File.ReadAllBytes(backup),out _);
    if(!File.ReadAllText("ViewerUpdateKey.cs").Contains(Convert.ToBase64String(recovered.ExportParameters(false).Modulus!)))
        throw new CryptographicException("Backup does not match the viewer.");
    File.WriteAllBytes(args[2]+".sig",recovered.SignData(File.ReadAllBytes(args[2]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
}
static string Prompt(string label)
{
    Console.Write(label+": ");
    var value=new StringBuilder();
    while(true){
        var key=Console.ReadKey(true);
        if(key.Key==ConsoleKey.Enter){Console.WriteLine();return value.ToString();}
        if(key.Key==ConsoleKey.Backspace && value.Length>0)value.Length--;
        else if(!char.IsControl(key.KeyChar))value.Append(key.KeyChar);
    }
}