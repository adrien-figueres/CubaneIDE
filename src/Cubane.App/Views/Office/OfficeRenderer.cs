using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;
using Cubane.Core.Office;

namespace Cubane.App.Views.Office;

/// <summary>Dessine la scène : ombres portées, formes pleines, écrans, puis vitres, avec lissage des contours.</summary>
internal sealed class OfficeRenderer
{
    private const int ShadowSize = 2048;
    private const int MaxSamples = 0x8D57;
    private readonly OfficeGl _gl;
    private readonly Mesh _fine, _coarse;
    private readonly Batch _solid = new(), _walls = new(), _ceiling = new(), _glass = new(), _people = new();
    private readonly Batch _screens = new(), _signs = new();
    private readonly int _scene, _depth, _panel, _copy, _samples;
    private int _emptyArray, _shadowMap, _shadowTarget, _atlas;
    private int _samplesTarget, _samplesColor, _samplesDepth, _resolveTarget, _resolveColor;
    private int _width, _height;

    private struct Mesh { public int Vertices, Indices, Count; }
    private sealed class Batch { public int Array, Buffer, Count; }

    public OfficeRenderer(GlInterface gl, GlVersion version)
    {
        _gl = new OfficeGl(gl, version);
        if (_gl.MaxTextureSize < OfficeBoards.Width) throw new NotSupportedException("La carte graphique ne gère pas les textures nécessaires.");
        string[] shape = ["aCorner", "aNormal", "iRow0", "iRow1", "iRow2", "iSize", "iColor"];
        _scene = _gl.Program(OfficeShaders.SolidVertex, OfficeShaders.SolidFragment, shape);
        _depth = _gl.Program(OfficeShaders.SolidVertex, OfficeShaders.DepthFragment, shape);
        _panel = _gl.Program(OfficeShaders.PanelVertex, OfficeShaders.PanelFragment, "aCorner", "iRow0", "iRow1", "iRow2", "iArea");
        _copy = _gl.Program(OfficeShaders.CopyVertex, OfficeShaders.CopyFragment);
        _fine = BuildMesh(3);
        _coarse = BuildMesh(1);
        foreach (var batch in new[] { _solid, _walls, _ceiling, _glass }) Prepare(batch, _coarse);
        Prepare(_people, _fine);
        PreparePanels(_screens);
        PreparePanels(_signs);
        _emptyArray = _gl.NewVertexArray();
        _gl.BindVertexArray(0);

        _gl.ActiveTexture(OfficeGl.Texture0);
        _shadowMap = Texture(OfficeGl.Linear);
        _gl.TextureStorage(OfficeGl.DepthComponent24, ShadowSize, ShadowSize, OfficeGl.DepthComponent, OfficeGl.UnsignedInt);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.CompareMode, OfficeGl.CompareRefToTexture);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.CompareFunc, OfficeGl.LessEqual);
        _shadowTarget = _gl.NewFramebuffer();
        _gl.BindFramebuffer(OfficeGl.Framebuffer, _shadowTarget);
        _gl.FramebufferTexture2D(OfficeGl.Framebuffer, OfficeGl.DepthAttachment, OfficeGl.Texture2D, _shadowMap, 0);

        _atlas = Texture(OfficeGl.LinearMipmapLinear);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.MaxLevel, 4);
        _gl.TextureStorage(OfficeGl.Rgba8, OfficeBoards.Width, OfficeBoards.Height, OfficeGl.Rgba, OfficeGl.UnsignedByte);
        _samples = Math.Min(4, _gl.Integer(MaxSamples));
    }

    private int Texture(int min)
    {
        var texture = _gl.NewTexture();
        _gl.BindTexture(OfficeGl.Texture2D, texture);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.MinFilter, min);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.MagFilter, OfficeGl.Linear);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.WrapS, OfficeGl.ClampToEdge);
        _gl.TexParameteri(OfficeGl.Texture2D, OfficeGl.WrapT, OfficeGl.ClampToEdge);
        return texture;
    }

    /// <summary>
    /// Cube dont chaque moitié de face porte le signe de son coin : le programme graphique écarte les coins et arrondit
    /// les arêtes, sans déformer l'arrondi quand la boîte est longue.
    /// </summary>
    private Mesh BuildMesh(int steps)
    {
        var vertices = new List<float>();
        var indices = new List<ushort>();
        var line = new List<(float Value, float Side)>();
        for (var i = 0; i <= steps; i++) line.Add((-MathF.Tan(MathF.PI / 4 * (steps - i) / steps), -1));
        for (var i = 0; i <= steps; i++) line.Add((MathF.Tan(MathF.PI / 4 * i / steps), 1));
        for (var face = 0; face < 6; face++)
        {
            var axis = face / 2;
            var sign = face % 2 == 0 ? 1f : -1f;
            var start = vertices.Count / 6;
            foreach (var (u, su) in line)
                foreach (var (v, sv) in line)
                {
                    Vector3 corner = default, normal = default;
                    corner[axis] = sign; normal[axis] = sign;
                    corner[(axis + 1) % 3] = su; normal[(axis + 1) % 3] = u;
                    corner[(axis + 2) % 3] = sv; normal[(axis + 2) % 3] = v;
                    normal = Vector3.Normalize(normal);
                    vertices.AddRange([corner.X, corner.Y, corner.Z, normal.X, normal.Y, normal.Z]);
                }
            var size = line.Count;
            for (var i = 0; i + 1 < size; i++)
                for (var j = 0; j + 1 < size; j++)
                {
                    int a = start + i * size + j, b = a + size, c = b + 1, d = a + 1;
                    int[] quad = sign > 0 ? [a, b, c, a, c, d] : [a, c, b, a, d, c];
                    foreach (var k in quad) indices.Add((ushort)k);
                }
        }
        var mesh = new Mesh { Vertices = _gl.NewBuffer(), Indices = _gl.NewBuffer(), Count = indices.Count };
        _gl.BindVertexArray(0);
        _gl.BindBuffer(OfficeGl.ArrayBuffer, mesh.Vertices);
        _gl.Upload<float>(OfficeGl.ArrayBuffer, CollectionsMarshal.AsSpan(vertices), OfficeGl.StaticDraw);
        // Un tableau de sommets doit être actif pour le profil « core » : celui-ci est propre à la création.
        var array = _gl.NewVertexArray();
        _gl.BindVertexArray(array);
        _gl.BindBuffer(OfficeGl.ElementArrayBuffer, mesh.Indices);
        _gl.Upload<ushort>(OfficeGl.ElementArrayBuffer, CollectionsMarshal.AsSpan(indices), OfficeGl.StaticDraw);
        _gl.BindVertexArray(0);
        _gl.FreeVertexArray(ref array);
        return mesh;
    }

    private void Prepare(Batch batch, Mesh mesh)
    {
        batch.Array = _gl.NewVertexArray();
        batch.Buffer = _gl.NewBuffer();
        _gl.BindVertexArray(batch.Array);
        _gl.BindBuffer(OfficeGl.ElementArrayBuffer, mesh.Indices);
        _gl.BindBuffer(OfficeGl.ArrayBuffer, mesh.Vertices);
        _gl.Attribute(0, 3, 24, 0, false);
        _gl.Attribute(1, 3, 24, 12, false);
        _gl.BindBuffer(OfficeGl.ArrayBuffer, batch.Buffer);
        for (var i = 0; i < 5; i++) _gl.Attribute(2 + i, 4, 80, i * 16, true);
    }

    // Peu de panneaux : leurs sommets sont développés, sans instanciation.
    private void PreparePanels(Batch batch)
    {
        batch.Array = _gl.NewVertexArray();
        batch.Buffer = _gl.NewBuffer();
        _gl.BindVertexArray(batch.Array);
        _gl.BindBuffer(OfficeGl.ArrayBuffer, batch.Buffer);
        _gl.Attribute(0, 2, 72, 0, false);
        for (var i = 0; i < 4; i++) _gl.Attribute(1 + i, 4, 72, 8 + i * 16, false);
    }

    private void Send(Batch batch, ShapeList shapes, int usage = OfficeGl.StaticDraw)
    {
        batch.Count = shapes.Items.Count;
        _gl.BindBuffer(OfficeGl.ArrayBuffer, batch.Buffer);
        _gl.Upload<Shape>(OfficeGl.ArrayBuffer, CollectionsMarshal.AsSpan(shapes.Items), usage);
    }

    private void Send(Batch batch, List<ImagePanel> panels)
    {
        ReadOnlySpan<Vector2> corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, -1), new(1, 1), new(-1, 1)];
        var data = new List<float>(panels.Count * 108);
        foreach (var p in panels)
            foreach (var c in corners)
            {
                data.AddRange([c.X, c.Y]);
                foreach (var v in new[] { p.Row0, p.Row1, p.Row2, p.Area }) data.AddRange([v.X, v.Y, v.Z, v.W]);
            }
        batch.Count = panels.Count * 6;
        _gl.BindBuffer(OfficeGl.ArrayBuffer, batch.Buffer);
        _gl.Upload<float>(OfficeGl.ArrayBuffer, CollectionsMarshal.AsSpan(data), OfficeGl.StaticDraw);
    }

    public void SendBuilding(OfficeScene scene)
    {
        Send(_solid, scene.Solid); Send(_walls, scene.Walls); Send(_ceiling, scene.Ceiling); Send(_glass, scene.Glass);
    }
    public void SendPeople(OfficeScene scene) => Send(_people, scene.People, OfficeGl.StreamDraw);
    public void SendPanels(OfficeScene scene) { Send(_screens, scene.Screens); Send(_signs, scene.Signs); }

    /// <summary>Envoie les écrans modifiés, quelques-uns par image pour ne pas la retarder.</summary>
    public void SendBoards(OfficeBoards boards, int most)
    {
        if (!boards.HasPending) return;
        _gl.ActiveTexture(OfficeGl.Texture0);
        _gl.BindTexture(OfficeGl.Texture2D, _atlas);
        for (var i = 0; i < most && boards.HasPending; i++)
        {
            var part = boards.Take();
            var handle = GCHandle.Alloc(part.Rgba, GCHandleType.Pinned);
            try { _gl.TexturePart(part.X, part.Y, OfficeBoards.CellWidth, OfficeBoards.CellHeight, handle.AddrOfPinnedObject()); }
            finally { handle.Free(); }
        }
        _gl.GenerateMipmap(OfficeGl.Texture2D);
    }

    private void Resize(int width, int height)
    {
        if (width == _width && height == _height) return;
        (_width, _height) = (width, height);
        FreeTargets();
        _samplesColor = _gl.NewRenderbuffer();
        _gl.BindRenderbuffer(OfficeGl.Renderbuffer, _samplesColor);
        _gl.RenderbufferStorageMultisample(OfficeGl.Renderbuffer, _samples, OfficeGl.Rgba8, width, height);
        _samplesDepth = _gl.NewRenderbuffer();
        _gl.BindRenderbuffer(OfficeGl.Renderbuffer, _samplesDepth);
        _gl.RenderbufferStorageMultisample(OfficeGl.Renderbuffer, _samples, OfficeGl.DepthComponent24, width, height);
        _samplesTarget = _gl.NewFramebuffer();
        _gl.BindFramebuffer(OfficeGl.Framebuffer, _samplesTarget);
        _gl.FramebufferRenderbuffer(OfficeGl.Framebuffer, OfficeGl.ColorAttachment0, OfficeGl.Renderbuffer, _samplesColor);
        _gl.FramebufferRenderbuffer(OfficeGl.Framebuffer, OfficeGl.DepthAttachment, OfficeGl.Renderbuffer, _samplesDepth);
        if (_gl.CheckFramebufferStatus(OfficeGl.Framebuffer) != OfficeGl.FramebufferComplete)
            throw new InvalidOperationException("Surface de rendu 3D refusée par le pilote graphique.");
        _gl.ActiveTexture(OfficeGl.Texture0);
        _resolveColor = Texture(OfficeGl.Linear);
        _gl.TextureStorage(OfficeGl.Rgba8, width, height, OfficeGl.Rgba, OfficeGl.UnsignedByte);
        _resolveTarget = _gl.NewFramebuffer();
        _gl.BindFramebuffer(OfficeGl.Framebuffer, _resolveTarget);
        _gl.FramebufferTexture2D(OfficeGl.Framebuffer, OfficeGl.ColorAttachment0, OfficeGl.Texture2D, _resolveColor, 0);
    }

    private void FreeTargets()
    {
        _gl.FreeFramebuffer(ref _samplesTarget); _gl.FreeFramebuffer(ref _resolveTarget);
        _gl.FreeRenderbuffer(ref _samplesColor); _gl.FreeRenderbuffer(ref _samplesDepth);
        _gl.FreeTexture(ref _resolveColor);
    }

    public void Render(int target, int width, int height, OfficeNavigator camera, OfficePalette palette)
    {
        Resize(width, height);
        var near = Math.Clamp(camera.Eye.Y * 0.05f, 0.06f, 2);
        var view = Matrix4x4.CreateLookAt(camera.Eye, camera.Eye + camera.Forward, Vector3.UnitY)
            * Perspective(camera.CurrentFieldOfView, (float)width / height, near, 260 + camera.Eye.Y * 4);
        var sun = Vector3.Normalize(new Vector3(-0.42f, 0.86f, 0.38f));
        var light = Light(camera, sun);
        var overhead = camera.Overhead;
        var cut = float.Lerp(2.81f, 1.05f, Math.Clamp(overhead * 1.4f, 0, 1));
        var fogStart = float.Lerp(34, camera.Distance + 34, overhead);

        _gl.Disable(OfficeGl.ScissorTest);
        _gl.Disable(OfficeGl.Blend);
        _gl.Enable(OfficeGl.DepthTest);
        _gl.DepthFunc(OfficeGl.LessEqual);
        _gl.DepthMask(true);
        _gl.Enable(OfficeGl.CullFace);

        // Ombres : les murs y sont toujours bas, sinon ils assombriraient toutes les pièces.
        _gl.BindFramebuffer(OfficeGl.Framebuffer, _shadowTarget);
        _gl.Viewport(0, 0, ShadowSize, ShadowSize);
        _gl.Clear(OfficeGl.DepthBufferBit);
        _gl.ColorMask(false);
        _gl.Enable(OfficeGl.PolygonOffsetFill);
        _gl.PolygonOffset(1.5f, 3);
        _gl.UseProgram(_depth);
        _gl.UniformMatrix(_gl.Uniform(_depth, "uView"), light);
        _gl.Uniform1f(_gl.Uniform(_depth, "uCut"), 100);
        Draw(_solid, _coarse);
        Draw(_people, _fine);
        _gl.Uniform1f(_gl.Uniform(_depth, "uCut"), 1.05f);
        Draw(_walls, _coarse);
        _gl.Disable(OfficeGl.PolygonOffsetFill);
        _gl.ColorMask(true);

        _gl.BindFramebuffer(OfficeGl.Framebuffer, _samplesTarget);
        _gl.Viewport(0, 0, width, height);
        _gl.ClearColor(palette.Fog.X, palette.Fog.Y, palette.Fog.Z, 1);
        _gl.Clear(OfficeGl.ColorBufferBit | OfficeGl.DepthBufferBit);
        _gl.ActiveTexture(OfficeGl.Texture0);
        _gl.BindTexture(OfficeGl.Texture2D, _shadowMap);
        _gl.UseProgram(_scene);
        _gl.UniformMatrix(_gl.Uniform(_scene, "uView"), view);
        _gl.UniformMatrix(_gl.Uniform(_scene, "uLight"), light);
        Set(_scene, "uEye", camera.Eye); Set(_scene, "uSun", sun); Set(_scene, "uSunColor", palette.Sun);
        Set(_scene, "uSky", palette.Sky); Set(_scene, "uBounce", palette.Bounce); Set(_scene, "uFog", palette.Fog);
        _gl.Uniform1f(_gl.Uniform(_scene, "uFogStart"), fogStart);
        _gl.Uniform1f(_gl.Uniform(_scene, "uAlpha"), 1);
        _gl.Uniform1i(_gl.Uniform(_scene, "uShadowMap"), 0);
        _gl.Uniform1f(_gl.Uniform(_scene, "uCut"), 100);
        Draw(_solid, _coarse);
        Draw(_people, _fine);
        if (camera.Eye.Y < 2.75f) Draw(_ceiling, _coarse);
        _gl.Uniform1f(_gl.Uniform(_scene, "uCut"), cut);
        Draw(_walls, _coarse);

        _gl.Disable(OfficeGl.CullFace);
        _gl.UseProgram(_panel);
        _gl.BindTexture(OfficeGl.Texture2D, _atlas);
        _gl.UniformMatrix(_gl.Uniform(_panel, "uView"), view);
        _gl.Uniform1i(_gl.Uniform(_panel, "uAtlas"), 0);
        Set(_panel, "uFog", palette.Fog); Set(_panel, "uEye", camera.Eye);
        _gl.Uniform1f(_gl.Uniform(_panel, "uFogStart"), fogStart);
        DrawPanels(_screens);
        if (cut > 2.8f) DrawPanels(_signs);
        _gl.Enable(OfficeGl.CullFace);

        _gl.UseProgram(_scene);
        _gl.BindTexture(OfficeGl.Texture2D, _shadowMap);
        _gl.Enable(OfficeGl.Blend);
        _gl.BlendFunc(OfficeGl.SrcAlpha, OfficeGl.OneMinusSrcAlpha);
        _gl.DepthMask(false);
        _gl.Uniform1f(_gl.Uniform(_scene, "uAlpha"), 0.05f);
        Draw(_glass, _coarse);
        _gl.DepthMask(true);
        _gl.Disable(OfficeGl.Blend);

        _gl.BindFramebuffer(OfficeGl.ReadFramebuffer, _samplesTarget);
        _gl.BindFramebuffer(OfficeGl.DrawFramebuffer, _resolveTarget);
        _gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, OfficeGl.ColorBufferBit, OfficeGl.Nearest);

        _gl.BindFramebuffer(OfficeGl.Framebuffer, target);
        _gl.Viewport(0, 0, width, height);
        _gl.Disable(OfficeGl.DepthTest);
        _gl.Disable(OfficeGl.CullFace);
        _gl.UseProgram(_copy);
        _gl.BindTexture(OfficeGl.Texture2D, _resolveColor);
        _gl.Uniform1i(_gl.Uniform(_copy, "uScene"), 0);
        _gl.BindVertexArray(_emptyArray);
        _gl.DrawArrays(OfficeGl.Triangles, 0, 3);
        _gl.BindVertexArray(0);
    }

    /// <summary>Dernière image rendue, ligne du bas en premier (vérifications visuelles).</summary>
    public (int Width, int Height, byte[] Rgba) Capture()
    {
        _gl.BindFramebuffer(OfficeGl.Framebuffer, _resolveTarget);
        return (_width, _height, _gl.Read(_width, _height));
    }

    private void Set(int program, string name, Vector3 v) => _gl.Uniform3f(_gl.Uniform(program, name), v.X, v.Y, v.Z);

    private void Draw(Batch batch, Mesh mesh)
    {
        if (batch.Count == 0) return;
        _gl.BindVertexArray(batch.Array);
        _gl.DrawInstanced(mesh.Count, batch.Count);
    }

    private void DrawPanels(Batch batch)
    {
        if (batch.Count == 0) return;
        _gl.BindVertexArray(batch.Array);
        _gl.DrawArrays(OfficeGl.Triangles, 0, batch.Count);
    }

    private static Matrix4x4 Perspective(float fov, float aspect, float near, float far)
    {
        var scale = 1 / MathF.Tan(fov / 2);
        return new Matrix4x4 { M11 = scale / aspect, M22 = scale, M33 = (far + near) / (near - far), M34 = -1, M43 = 2 * far * near / (near - far) };
    }

    private static Matrix4x4 Light(OfficeNavigator camera, Vector3 sun)
    {
        var radius = float.Lerp(15, Math.Clamp(camera.Distance * 0.75f, 12, 75), camera.Overhead);
        var down = camera.Forward.Y < -0.05f ? camera.Eye.Y / -camera.Forward.Y : radius * 0.7f;
        var center = camera.Eye + camera.Forward * Math.Min(down, float.Lerp(radius * 0.7f, 400, camera.Overhead));
        center.Y = 0;
        var view = Matrix4x4.CreateLookAt(sun * 60, Vector3.Zero, Vector3.UnitY);
        // Calé sur les pixels de l'ombre : son contour ne tremble pas quand on se déplace.
        var texel = radius * 2 / ShadowSize;
        var at = Vector3.Transform(center, view);
        var x = MathF.Round(at.X / texel) * texel;
        var y = MathF.Round(at.Y / texel) * texel;
        const float near = -120, far = 240;
        return view * new Matrix4x4
        {
            M11 = 1 / radius, M22 = 1 / radius, M33 = -2 / (far - near), M41 = -x / radius, M42 = -y / radius,
            M43 = -(far + near) / (far - near), M44 = 1,
        };
    }

    public void Free()
    {
        FreeTargets();
        foreach (var batch in new[] { _solid, _walls, _ceiling, _glass, _people, _screens, _signs })
        {
            _gl.FreeVertexArray(ref batch.Array);
            _gl.FreeBuffer(ref batch.Buffer);
        }
        foreach (var mesh in new[] { _fine, _coarse })
        {
            var (vertices, indices) = (mesh.Vertices, mesh.Indices);
            _gl.FreeBuffer(ref vertices);
            _gl.FreeBuffer(ref indices);
        }
        _gl.FreeVertexArray(ref _emptyArray);
        _gl.FreeFramebuffer(ref _shadowTarget);
        _gl.FreeTexture(ref _shadowMap);
        _gl.FreeTexture(ref _atlas);
        foreach (var program in new[] { _scene, _depth, _panel, _copy }) _gl.DeleteProgram(program);
    }
}
