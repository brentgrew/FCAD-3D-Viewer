using System.Runtime.InteropServices;
using FCAD3DViewer.Models;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace FCAD3DViewer.Rendering;

public enum ShadingMode
{
    Solid = 0,
    WireframeOverlay = 1,
    WireframeOnly = 2,
    XRay = 3,
    Normals = 4
}

public sealed class MeshRenderer : IDisposable
{
    private int _bgProgram;
    private int _meshProgram;
    private int _lineProgram;

    private int _emptyVao;

    private int _meshVao;
    private int _meshVbo;
    private int _meshEbo;
    private int _meshVertexCount;
    private int _meshIndexCount;
    private bool _meshIsIndexed;

    private int _gridVao;
    private int _gridVbo;
    private int _gridVertexCount;

    private int _bboxVao;
    private int _bboxVbo;
    private bool _hasBbox;

    private int _gizmoVao;
    private int _gizmoVbo;

    private bool _initialized;

    // Cached uniform locations
    private int _uMvp, _uCameraPos, _uFlatShading, _uMode, _uOverrideColor, _uUseOverrideColor;
    private int _uKeyDir, _uFillDir, _uRimDir, _uUpDir;
    private int _uKeyColor, _uFillColor, _uRimColor, _uAmbSky, _uAmbGround;
    private int _uBrightness, _uAmbientStrength, _uSpecular, _uShininess;
    private int _uLineMvp;

    public ShadingMode ShadingMode { get; set; } = ShadingMode.Solid;
    public LightingSettings Lighting { get; } = new();
    public bool FlatShading { get; set; }
    public bool ShowGrid { get; set; } = true;
    public bool ShowBoundingBox { get; set; }
    public bool ShowAxisGizmo { get; set; } = true;

    public void Initialize()
    {
        if (_initialized) return;

        _bgProgram = CreateProgram(BgVertexShader, BgFragmentShader);
        _meshProgram = CreateProgram(MeshVertexShader, MeshFragmentShader);
        _lineProgram = CreateProgram(LineVertexShader, LineFragmentShader);

        _uMvp = GL.GetUniformLocation(_meshProgram, "uMvp");
        _uCameraPos = GL.GetUniformLocation(_meshProgram, "uCameraPos");
        _uFlatShading = GL.GetUniformLocation(_meshProgram, "uFlatShading");
        _uMode = GL.GetUniformLocation(_meshProgram, "uMode");
        _uOverrideColor = GL.GetUniformLocation(_meshProgram, "uOverrideColor");
        _uUseOverrideColor = GL.GetUniformLocation(_meshProgram, "uUseOverrideColor");
        _uKeyDir = GL.GetUniformLocation(_meshProgram, "uKeyDir");
        _uFillDir = GL.GetUniformLocation(_meshProgram, "uFillDir");
        _uRimDir = GL.GetUniformLocation(_meshProgram, "uRimDir");
        _uUpDir = GL.GetUniformLocation(_meshProgram, "uUpDir");
        _uKeyColor = GL.GetUniformLocation(_meshProgram, "uKeyColor");
        _uFillColor = GL.GetUniformLocation(_meshProgram, "uFillColor");
        _uRimColor = GL.GetUniformLocation(_meshProgram, "uRimColor");
        _uAmbSky = GL.GetUniformLocation(_meshProgram, "uAmbSky");
        _uAmbGround = GL.GetUniformLocation(_meshProgram, "uAmbGround");
        _uBrightness = GL.GetUniformLocation(_meshProgram, "uBrightness");
        _uAmbientStrength = GL.GetUniformLocation(_meshProgram, "uAmbientStrength");
        _uSpecular = GL.GetUniformLocation(_meshProgram, "uSpecular");
        _uShininess = GL.GetUniformLocation(_meshProgram, "uShininess");
        _uLineMvp = GL.GetUniformLocation(_lineProgram, "uMvp");

        _emptyVao = GL.GenVertexArray();
        BuildAxisGizmo();

        GL.Enable(EnableCap.DepthTest);
        GL.DepthFunc(DepthFunction.Less);
        GL.Enable(EnableCap.Multisample);

        _initialized = true;
    }

    public void UploadMesh(MeshData mesh, bool isZUp)
    {
        DeleteMeshBuffers();

        _meshVertexCount = mesh.VertexCount;
        _meshIsIndexed = mesh.Indices is { Length: > 0 };
        _meshIndexCount = _meshIsIndexed ? mesh.Indices!.Length : 0;

        if (_meshVertexCount == 0)
        {
            _hasBbox = false;
            return;
        }

        _meshVao = GL.GenVertexArray();
        _meshVbo = GL.GenBuffer();

        GL.BindVertexArray(_meshVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _meshVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, mesh.Vertices.Length * sizeof(float), mesh.Vertices, BufferUsageHint.StaticDraw);

        int stride = MeshData.FloatsPerVertex * sizeof(float);
        // Position
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
        // Normal
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));
        // Color
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, 6 * sizeof(float));

        if (_meshIsIndexed)
        {
            _meshEbo = GL.GenBuffer();
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _meshEbo);
            GL.BufferData(BufferTarget.ElementArrayBuffer, mesh.Indices!.Length * sizeof(uint), mesh.Indices, BufferUsageHint.StaticDraw);
        }

        GL.BindVertexArray(0);

        RebuildGrid(mesh, isZUp);
        RebuildBoundingBox(mesh);
    }

    public void RebuildGrid(MeshData? mesh, bool isZUp)
    {
        if (_gridVao != 0)
        {
            GL.DeleteVertexArray(_gridVao);
            GL.DeleteBuffer(_gridVbo);
            _gridVao = _gridVbo = 0;
        }

        float radius = mesh is not null ? MathF.Max(mesh.BoundingRadius, 0.5f) : 5f;
        float floor = 0f;
        float cx = 0f, cy = 0f;

        if (mesh is not null && mesh.VertexCount > 0)
        {
            floor = isZUp ? mesh.BoundsMin.Z : mesh.BoundsMin.Y;
            cx = mesh.Center.X;
            cy = isZUp ? mesh.Center.Y : mesh.Center.Z;
        }

        // Choose nice power-of-10 grid step
        float rawStep = radius * 0.25f;
        float exp = MathF.Floor(MathF.Log10(MathF.Max(rawStep, 1e-4f)));
        float pow10 = MathF.Pow(10f, exp);
        float norm = rawStep / pow10;
        float step = norm < 2f ? pow10 : norm < 5f ? 2f * pow10 : 5f * pow10;

        int halfLines = 15;
        float extent = halfLines * step;

        float snapX = MathF.Round(cx / step) * step;
        float snapY = MathF.Round(cy / step) * step;

        var lines = new List<float>((halfLines * 2 + 1) * 4 * 6);

        void AddLine(float x0, float y0, float z0, float x1, float y1, float z1, float r, float g, float b)
        {
            lines.Add(x0); lines.Add(y0); lines.Add(z0); lines.Add(r); lines.Add(g); lines.Add(b);
            lines.Add(x1); lines.Add(y1); lines.Add(z1); lines.Add(r); lines.Add(g); lines.Add(b);
        }

        for (int i = -halfLines; i <= halfLines; i++)
        {
            bool major = (i % 5) == 0;
            bool center = i == 0;
            float c = center ? 0.34f : major ? 0.26f : 0.19f;

            float off = i * step;
            if (isZUp)
            {
                float x = snapX + off;
                float y = snapY + off;
                AddLine(x, snapY - extent, floor, x, snapY + extent, floor, c, c, c + 0.02f);
                AddLine(snapX - extent, y, floor, snapX + extent, y, floor, c, c, c + 0.02f);
            }
            else
            {
                float x = snapX + off;
                float z = snapY + off;
                AddLine(x, floor, snapY - extent, x, floor, snapY + extent, c, c, c + 0.02f);
                AddLine(snapX - extent, floor, z, snapX + extent, floor, z, c, c, c + 0.02f);
            }
        }

        var arr = lines.ToArray();
        _gridVertexCount = arr.Length / 6;
        UploadLineBuffer(arr, out _gridVao, out _gridVbo);
    }

    private void RebuildBoundingBox(MeshData mesh)
    {
        if (_bboxVao != 0)
        {
            GL.DeleteVertexArray(_bboxVao);
            GL.DeleteBuffer(_bboxVbo);
            _bboxVao = _bboxVbo = 0;
        }

        var mn = mesh.BoundsMin;
        var mx = mesh.BoundsMax;
        const float r = 0.29f, g = 0.65f, b = 0.98f;

        float[] verts =
        [
            // Bottom rectangle
            mn.X, mn.Y, mn.Z, r, g, b,  mx.X, mn.Y, mn.Z, r, g, b,
            mx.X, mn.Y, mn.Z, r, g, b,  mx.X, mx.Y, mn.Z, r, g, b,
            mx.X, mx.Y, mn.Z, r, g, b,  mn.X, mx.Y, mn.Z, r, g, b,
            mn.X, mx.Y, mn.Z, r, g, b,  mn.X, mn.Y, mn.Z, r, g, b,
            // Top rectangle
            mn.X, mn.Y, mx.Z, r, g, b,  mx.X, mn.Y, mx.Z, r, g, b,
            mx.X, mn.Y, mx.Z, r, g, b,  mx.X, mx.Y, mx.Z, r, g, b,
            mx.X, mx.Y, mx.Z, r, g, b,  mn.X, mx.Y, mx.Z, r, g, b,
            mn.X, mx.Y, mx.Z, r, g, b,  mn.X, mn.Y, mx.Z, r, g, b,
            // Vertical edges
            mn.X, mn.Y, mn.Z, r, g, b,  mn.X, mn.Y, mx.Z, r, g, b,
            mx.X, mn.Y, mn.Z, r, g, b,  mx.X, mn.Y, mx.Z, r, g, b,
            mx.X, mx.Y, mn.Z, r, g, b,  mx.X, mx.Y, mx.Z, r, g, b,
            mn.X, mx.Y, mn.Z, r, g, b,  mn.X, mx.Y, mx.Z, r, g, b,
        ];

        UploadLineBuffer(verts, out _bboxVao, out _bboxVbo);
        _hasBbox = true;
    }

    private void BuildAxisGizmo()
    {
        float[] verts =
        [
            // X axis (Red)
            0, 0, 0, 0.95f, 0.28f, 0.28f,   1, 0, 0, 0.95f, 0.28f, 0.28f,
            // Y axis (Green)
            0, 0, 0, 0.28f, 0.88f, 0.42f,   0, 1, 0, 0.28f, 0.88f, 0.42f,
            // Z axis (Blue)
            0, 0, 0, 0.30f, 0.60f, 0.98f,   0, 0, 1, 0.30f, 0.60f, 0.98f,
        ];
        UploadLineBuffer(verts, out _gizmoVao, out _gizmoVbo);
    }

    private static void UploadLineBuffer(float[] data, out int vao, out int vbo)
    {
        vao = GL.GenVertexArray();
        vbo = GL.GenBuffer();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, data.Length * sizeof(float), data, BufferUsageHint.StaticDraw);
        int stride = 6 * sizeof(float);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));
        GL.BindVertexArray(0);
    }

    public void Render(int width, int height, OrbitCamera camera)
    {
        if (!_initialized || width <= 0 || height <= 0) return;

        GL.Viewport(0, 0, width, height);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        // 1. Studio gradient background
        GL.Disable(EnableCap.DepthTest);
        GL.UseProgram(_bgProgram);
        GL.BindVertexArray(_emptyVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        GL.Enable(EnableCap.DepthTest);

        float aspect = (float)width / height;
        Matrix4 view = camera.GetViewMatrix();
        Matrix4 proj = camera.GetProjectionMatrix(aspect);
        Matrix4 mvp = view * proj;

        // 2. Ground grid
        if (ShowGrid && _gridVao != 0)
        {
            GL.UseProgram(_lineProgram);
            GL.UniformMatrix4(_uLineMvp, false, ref mvp);
            GL.BindVertexArray(_gridVao);
            GL.LineWidth(1f);
            GL.DrawArrays(PrimitiveType.Lines, 0, _gridVertexCount);
        }

        // 3. Mesh
        if (_meshVao != 0 && _meshVertexCount > 0)
        {
            GL.UseProgram(_meshProgram);
            GL.UniformMatrix4(_uMvp, false, ref mvp);
            var camPos = camera.GetPosition();
            GL.Uniform3(_uCameraPos, camPos);
            GL.Uniform1(_uFlatShading, FlatShading ? 1 : 0);

            Lighting.ComputeLightDirections(camera, out var keyDir, out var fillDir, out var rimDir, out var upDir);
            GL.Uniform3(_uKeyDir, keyDir);
            GL.Uniform3(_uFillDir, fillDir);
            GL.Uniform3(_uRimDir, rimDir);
            GL.Uniform3(_uUpDir, upDir);
            GL.Uniform3(_uKeyColor, Lighting.KeyColor);
            GL.Uniform3(_uFillColor, Lighting.FillColor);
            GL.Uniform3(_uRimColor, Lighting.RimColor);
            GL.Uniform3(_uAmbSky, Lighting.AmbientSky);
            GL.Uniform3(_uAmbGround, Lighting.AmbientGround);
            GL.Uniform1(_uBrightness, Lighting.Brightness);
            GL.Uniform1(_uAmbientStrength, Lighting.AmbientStrength);
            GL.Uniform1(_uSpecular, Lighting.Specular);
            GL.Uniform1(_uShininess, Lighting.Shininess);

            GL.BindVertexArray(_meshVao);

            switch (ShadingMode)
            {
                case ShadingMode.Solid:
                    GL.Uniform1(_uMode, 0);
                    GL.Uniform1(_uUseOverrideColor, 0);
                    DrawMeshGeometry();
                    break;

                case ShadingMode.WireframeOverlay:
                    GL.Enable(EnableCap.PolygonOffsetFill);
                    GL.PolygonOffset(1.0f, 1.0f);
                    GL.Uniform1(_uMode, 0);
                    GL.Uniform1(_uUseOverrideColor, 0);
                    DrawMeshGeometry();
                    GL.Disable(EnableCap.PolygonOffsetFill);

                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Line);
                    GL.Uniform1(_uMode, 2);
                    GL.Uniform1(_uUseOverrideColor, 1);
                    GL.Uniform3(_uOverrideColor, new Vector3(0.08f, 0.10f, 0.14f));
                    DrawMeshGeometry();
                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
                    break;

                case ShadingMode.WireframeOnly:
                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Line);
                    GL.Uniform1(_uMode, 2);
                    GL.Uniform1(_uUseOverrideColor, 1);
                    GL.Uniform3(_uOverrideColor, new Vector3(0.45f, 0.78f, 0.98f));
                    DrawMeshGeometry();
                    GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
                    break;

                case ShadingMode.XRay:
                    GL.Enable(EnableCap.Blend);
                    GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                    GL.DepthMask(false);
                    GL.Uniform1(_uMode, 3);
                    GL.Uniform1(_uUseOverrideColor, 0);
                    DrawMeshGeometry();
                    GL.DepthMask(true);
                    GL.Disable(EnableCap.Blend);
                    break;

                case ShadingMode.Normals:
                    GL.Uniform1(_uMode, 4);
                    GL.Uniform1(_uUseOverrideColor, 0);
                    DrawMeshGeometry();
                    break;
            }
        }

        // 4. Bounding Box
        if (ShowBoundingBox && _hasBbox && _bboxVao != 0)
        {
            GL.UseProgram(_lineProgram);
            GL.UniformMatrix4(_uLineMvp, false, ref mvp);
            GL.BindVertexArray(_bboxVao);
            GL.LineWidth(1.5f);
            GL.DrawArrays(PrimitiveType.Lines, 0, 24);
        }

        // 5. Corner Axis Gizmo
        if (ShowAxisGizmo && _gizmoVao != 0)
        {
            int gizmoSize = Math.Clamp(Math.Min(width, height) / 7, 56, 96);
            GL.Viewport(12, 12, gizmoSize, gizmoSize);
            GL.Clear(ClearBufferMask.DepthBufferBit);

            Matrix4 gView = camera.GetGizmoViewMatrix();
            Matrix4 gProj = Matrix4.CreateOrthographic(3.0f, 3.0f, 0.1f, 10f);
            Matrix4 gMvp = gView * gProj;

            GL.UseProgram(_lineProgram);
            GL.UniformMatrix4(_uLineMvp, false, ref gMvp);
            GL.BindVertexArray(_gizmoVao);
            GL.LineWidth(2.5f);
            GL.DrawArrays(PrimitiveType.Lines, 0, 6);
            GL.LineWidth(1f);
        }

        GL.BindVertexArray(0);
    }

    private void DrawMeshGeometry()
    {
        if (_meshIsIndexed)
            GL.DrawElements(PrimitiveType.Triangles, _meshIndexCount, DrawElementsType.UnsignedInt, 0);
        else
            GL.DrawArrays(PrimitiveType.Triangles, 0, _meshVertexCount);
    }

    private void DeleteMeshBuffers()
    {
        if (_meshVao != 0) { GL.DeleteVertexArray(_meshVao); _meshVao = 0; }
        if (_meshVbo != 0) { GL.DeleteBuffer(_meshVbo); _meshVbo = 0; }
        if (_meshEbo != 0) { GL.DeleteBuffer(_meshEbo); _meshEbo = 0; }
        _meshVertexCount = 0;
        _meshIndexCount = 0;
        _meshIsIndexed = false;
    }

    private static int CreateProgram(string vertSrc, string fragSrc)
    {
        int vs = CompileShader(ShaderType.VertexShader, vertSrc);
        int fs = CompileShader(ShaderType.FragmentShader, fragSrc);
        int prog = GL.CreateProgram();
        GL.AttachShader(prog, vs);
        GL.AttachShader(prog, fs);
        GL.LinkProgram(prog);
        GL.GetProgram(prog, GetProgramParameterName.LinkStatus, out int status);
        if (status == 0)
            throw new Exception("Shader link failed: " + GL.GetProgramInfoLog(prog));
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        return prog;
    }

    private static int CompileShader(ShaderType type, string src)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, src);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int status);
        if (status == 0)
            throw new Exception($"{type} compile failed: " + GL.GetShaderInfoLog(shader));
        return shader;
    }

    public void Dispose()
    {
        if (!_initialized) return;
        DeleteMeshBuffers();
        if (_gridVao != 0) { GL.DeleteVertexArray(_gridVao); GL.DeleteBuffer(_gridVbo); }
        if (_bboxVao != 0) { GL.DeleteVertexArray(_bboxVao); GL.DeleteBuffer(_bboxVbo); }
        if (_gizmoVao != 0) { GL.DeleteVertexArray(_gizmoVao); GL.DeleteBuffer(_gizmoVbo); }
        if (_emptyVao != 0) GL.DeleteVertexArray(_emptyVao);
        if (_bgProgram != 0) GL.DeleteProgram(_bgProgram);
        if (_meshProgram != 0) GL.DeleteProgram(_meshProgram);
        if (_lineProgram != 0) GL.DeleteProgram(_lineProgram);
        _initialized = false;
    }

    private const string BgVertexShader = """
        #version 330 core
        out vec2 vUv;
        void main() {
            vec2 pos = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = pos;
            gl_Position = vec4(pos * 2.0 - 1.0, 0.9999, 1.0);
        }
        """;

    private const string BgFragmentShader = """
        #version 330 core
        in vec2 vUv;
        out vec4 FragColor;
        void main() {
            vec3 top = vec3(0.11, 0.125, 0.155);
            vec3 bot = vec3(0.065, 0.072, 0.090);
            float d = length(vUv - vec2(0.5, 0.55));
            vec3 col = mix(top, bot, clamp(d * 1.15, 0.0, 1.0));
            FragColor = vec4(col, 1.0);
        }
        """;

    private const string MeshVertexShader = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec3 aColor;

        uniform mat4 uMvp;

        out vec3 vWorldPos;
        out vec3 vNormal;
        out vec3 vColor;

        void main() {
            vWorldPos = aPos;
            vNormal = aNormal;
            vColor = aColor;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string MeshFragmentShader = """
        #version 330 core
        in vec3 vWorldPos;
        in vec3 vNormal;
        in vec3 vColor;

        uniform vec3 uCameraPos;
        uniform int uFlatShading;
        uniform int uMode;
        uniform vec3 uOverrideColor;
        uniform int uUseOverrideColor;

        uniform vec3 uKeyDir;
        uniform vec3 uFillDir;
        uniform vec3 uRimDir;
        uniform vec3 uUpDir;
        uniform vec3 uKeyColor;
        uniform vec3 uFillColor;
        uniform vec3 uRimColor;
        uniform vec3 uAmbSky;
        uniform vec3 uAmbGround;
        uniform float uBrightness;
        uniform float uAmbientStrength;
        uniform float uSpecular;
        uniform float uShininess;

        out vec4 FragColor;

        void main() {
            if (uUseOverrideColor == 1) {
                FragColor = vec4(uOverrideColor, 1.0);
                return;
            }

            vec3 N;
            if (uFlatShading == 1) {
                vec3 fdx = dFdx(vWorldPos);
                vec3 fdy = dFdy(vWorldPos);
                vec3 fn = cross(fdx, fdy);
                N = length(fn) > 1e-8 ? normalize(fn) : vec3(0.0, 1.0, 0.0);
            } else {
                N = length(vNormal) > 1e-6 ? normalize(vNormal) : vec3(0.0, 1.0, 0.0);
            }

            if (!gl_FrontFacing) {
                N = -N;
            }

            if (uMode == 4) {
                // Normal map visualization
                FragColor = vec4(N * 0.5 + 0.5, 1.0);
                return;
            }

            vec3 V = normalize(uCameraPos - vWorldPos);

            if (uMode == 3) {
                // X-Ray fresnel translucency
                float fresnel = pow(1.0 - max(dot(N, V), 0.0), 1.8);
                vec3 xrayCol = mix(vec3(0.18, 0.52, 0.85), vec3(0.70, 0.92, 1.0), fresnel);
                float alpha = mix(0.14, 0.72, fresnel);
                FragColor = vec4(xrayCol, alpha);
                return;
            }

            float diff1 = max(dot(N, uKeyDir), 0.0);
            float diff2 = max(dot(N, uFillDir), 0.0);
            float diff3 = max(dot(N, uRimDir), 0.0);

            vec3 H1 = normalize(uKeyDir + V);
            float spec = pow(max(dot(N, H1), 0.0), uShininess) * uSpecular * uBrightness;

            // Hemisphere ambient
            float hemi = dot(N, uUpDir) * 0.5 + 0.5;
            vec3 ambient = mix(uAmbGround, uAmbSky, hemi) * uAmbientStrength;

            vec3 direct = (uKeyColor * diff1 + uFillColor * diff2 + uRimColor * diff3) * uBrightness;
            vec3 light = ambient + direct;

            vec3 col = vColor * light + uKeyColor * spec;
            // Gentle tone mapping
            col = col / (col + vec3(0.22)) * 1.18;
            FragColor = vec4(clamp(col, 0.0, 1.0), 1.0);
        }
        """;

    private const string LineVertexShader = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aColor;
        uniform mat4 uMvp;
        out vec3 vColor;
        void main() {
            vColor = aColor;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string LineFragmentShader = """
        #version 330 core
        in vec3 vColor;
        out vec4 FragColor;
        void main() {
            FragColor = vec4(vColor, 1.0);
        }
        """;
}
