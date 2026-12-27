using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;

namespace Cubane.App.Views.Office;

/// <summary>
/// Fonctions OpenGL utilisées par la scène, communes à OpenGL 3.3 et OpenGL ES 3.0 (ANGLE sous Windows).
/// Chargées par <see cref="GlInterface.GetProcAddress(string)"/> : aucune bibliothèque supplémentaire.
/// </summary>
internal sealed class OfficeGl
{
    public const int Triangles = 4, UnsignedShort = 0x1403, Float = 0x1406, UnsignedByte = 0x1401, UnsignedInt = 0x1405;
    public const int ArrayBuffer = 0x8892, ElementArrayBuffer = 0x8893, StaticDraw = 0x88E4, StreamDraw = 0x88E0;
    public const int VertexShader = 0x8B31, FragmentShader = 0x8B30;
    public const int Texture2D = 0x0DE1, Texture0 = 0x84C0, Rgba = 0x1908, Rgba8 = 0x8058, DepthComponent = 0x1902, DepthComponent24 = 0x81A6;
    public const int Framebuffer = 0x8D40, ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9, Renderbuffer = 0x8D41;
    public const int ColorAttachment0 = 0x8CE0, DepthAttachment = 0x8D00, FramebufferComplete = 0x8CD5;
    public const int ColorBufferBit = 0x4000, DepthBufferBit = 0x100;
    public const int DepthTest = 0x0B71, CullFace = 0x0B44, Blend = 0x0BE2, PolygonOffsetFill = 0x8037, ScissorTest = 0x0C11;
    public const int Nearest = 0x2600, Linear = 0x2601, LinearMipmapLinear = 0x2703;
    public const int MagFilter = 0x2800, MinFilter = 0x2801, WrapS = 0x2802, WrapT = 0x2803, MaxLevel = 0x813D, ClampToEdge = 0x812F;
    public const int CompareMode = 0x884C, CompareFunc = 0x884D, CompareRefToTexture = 0x884E;
    public const int LessEqual = 0x0203, SrcAlpha = 0x0302, OneMinusSrcAlpha = 0x0303;
    private const int CompileStatus = 0x8B81, LinkStatus = 0x8B82, MaxTextureSizeName = 0x0D33;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call0();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call1(int a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call2(int a, int b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call3(int a, int b, int c);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call4(int a, int b, int c, int d);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call5(int a, int b, int c, int d, int e);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Call10(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Floats2(float a, float b);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Floats4(float a, float b, float c, float d);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Uniform1(int location, float a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void Uniform3(int location, float a, float b, float c);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate int Create0();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate int Create1(int a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Names(int n, ref int name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void GetInt(int name, ref int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void GetObject(int target, int name, ref int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void GetLog(int target, int max, ref int length, IntPtr text);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Data(int target, IntPtr size, IntPtr data, int usage);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Attrib(int index, int size, int type, byte normalized, int stride, IntPtr offset);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BindName(int program, int index, [MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Locate(int program, [MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Source(int shader, int count, ref IntPtr text, ref int length);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Matrix(int location, int count, byte transpose, ref Matrix4x4 value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Elements(int mode, int count, int type, IntPtr offset, int instances);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Image(int target, int level, int format, int w, int h, int border, int source, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void SubImage(int target, int level, int x, int y, int w, int h, int format, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Pixels(int x, int y, int w, int h, int format, int type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Mask(byte r, byte g, byte b, byte a);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Flag(byte value);

    private readonly GlInterface _gl;
    private readonly bool _es;

    public readonly Call1 Clear, Enable, Disable, DepthFunc, UseProgram, CompileShader, LinkProgram, DeleteShader, DeleteProgram, BindVertexArray, EnableVertexAttribArray, ActiveTexture, GenerateMipmap;
    public readonly Call2 BindBuffer, AttachShader, VertexAttribDivisor, BindTexture, BindFramebuffer, BindRenderbuffer, BlendFunc, Uniform1i;
    public readonly Call3 TexParameteri, DrawArrays;
    public readonly Call4 Viewport, FramebufferRenderbuffer;
    public readonly Call5 FramebufferTexture2D, RenderbufferStorageMultisample;
    public readonly Call10 BlitFramebuffer;
    public readonly Floats4 ClearColor;
    public readonly Floats2 PolygonOffset;
    public readonly Uniform1 Uniform1f;
    public readonly Uniform3 Uniform3f;
    public readonly Create0 CreateProgram;
    public readonly Create1 CreateShader, CheckFramebufferStatus;
    private readonly Names _genBuffers, _genArrays, _genTextures, _genFramebuffers, _genRenderbuffers;
    private readonly Names _deleteBuffers, _deleteArrays, _deleteTextures, _deleteFramebuffers, _deleteRenderbuffers;
    private readonly GetInt _getInteger;
    private readonly GetObject _getShader, _getProgram;
    private readonly GetLog _shaderLog, _programLog;
    private readonly Data _bufferData;
    private readonly Attrib _attrib;
    private readonly BindName _bindAttrib;
    private readonly Locate _uniform;
    private readonly Source _source;
    private readonly Matrix _matrix;
    private readonly Elements _elements;
    private readonly Image _image;
    private readonly SubImage _subImage;
    private readonly Pixels _readPixels;
    private readonly Mask _colorMask;
    private readonly Flag _depthMask;

    public int MaxTextureSize { get; }

    public OfficeGl(GlInterface gl, GlVersion version)
    {
        _gl = gl;
        _es = version.Type == GlProfileType.OpenGLES;
        if (_es ? version.Major < 3 : version.Major < 3 || version.Major == 3 && version.Minor < 3)
            throw new NotSupportedException($"OpenGL {(_es ? "ES " : "")}{version.Major}.{version.Minor} est trop ancien pour la vue 3D.");
        Clear = Load<Call1>("glClear"); Enable = Load<Call1>("glEnable"); Disable = Load<Call1>("glDisable"); DepthFunc = Load<Call1>("glDepthFunc");
        UseProgram = Load<Call1>("glUseProgram"); CompileShader = Load<Call1>("glCompileShader"); LinkProgram = Load<Call1>("glLinkProgram");
        DeleteShader = Load<Call1>("glDeleteShader"); DeleteProgram = Load<Call1>("glDeleteProgram"); BindVertexArray = Load<Call1>("glBindVertexArray");
        EnableVertexAttribArray = Load<Call1>("glEnableVertexAttribArray"); ActiveTexture = Load<Call1>("glActiveTexture"); GenerateMipmap = Load<Call1>("glGenerateMipmap");
        BindBuffer = Load<Call2>("glBindBuffer"); AttachShader = Load<Call2>("glAttachShader"); VertexAttribDivisor = Load<Call2>("glVertexAttribDivisor");
        BindTexture = Load<Call2>("glBindTexture"); BindFramebuffer = Load<Call2>("glBindFramebuffer"); BindRenderbuffer = Load<Call2>("glBindRenderbuffer");
        BlendFunc = Load<Call2>("glBlendFunc"); Uniform1i = Load<Call2>("glUniform1i");
        TexParameteri = Load<Call3>("glTexParameteri"); DrawArrays = Load<Call3>("glDrawArrays");
        Viewport = Load<Call4>("glViewport"); FramebufferRenderbuffer = Load<Call4>("glFramebufferRenderbuffer");
        FramebufferTexture2D = Load<Call5>("glFramebufferTexture2D"); RenderbufferStorageMultisample = Load<Call5>("glRenderbufferStorageMultisample");
        BlitFramebuffer = Load<Call10>("glBlitFramebuffer");
        ClearColor = Load<Floats4>("glClearColor"); PolygonOffset = Load<Floats2>("glPolygonOffset");
        Uniform1f = Load<Uniform1>("glUniform1f"); Uniform3f = Load<Uniform3>("glUniform3f");
        CreateProgram = Load<Create0>("glCreateProgram"); CreateShader = Load<Create1>("glCreateShader"); CheckFramebufferStatus = Load<Create1>("glCheckFramebufferStatus");
        _genBuffers = Load<Names>("glGenBuffers"); _genArrays = Load<Names>("glGenVertexArrays"); _genTextures = Load<Names>("glGenTextures");
        _genFramebuffers = Load<Names>("glGenFramebuffers"); _genRenderbuffers = Load<Names>("glGenRenderbuffers");
        _deleteBuffers = Load<Names>("glDeleteBuffers"); _deleteArrays = Load<Names>("glDeleteVertexArrays"); _deleteTextures = Load<Names>("glDeleteTextures");
        _deleteFramebuffers = Load<Names>("glDeleteFramebuffers"); _deleteRenderbuffers = Load<Names>("glDeleteRenderbuffers");
        _getInteger = Load<GetInt>("glGetIntegerv"); _getShader = Load<GetObject>("glGetShaderiv"); _getProgram = Load<GetObject>("glGetProgramiv");
        _shaderLog = Load<GetLog>("glGetShaderInfoLog"); _programLog = Load<GetLog>("glGetProgramInfoLog");
        _bufferData = Load<Data>("glBufferData"); _attrib = Load<Attrib>("glVertexAttribPointer"); _bindAttrib = Load<BindName>("glBindAttribLocation");
        _uniform = Load<Locate>("glGetUniformLocation"); _source = Load<Source>("glShaderSource"); _matrix = Load<Matrix>("glUniformMatrix4fv");
        _elements = Load<Elements>("glDrawElementsInstanced"); _image = Load<Image>("glTexImage2D"); _subImage = Load<SubImage>("glTexSubImage2D");
        _readPixels = Load<Pixels>("glReadPixels"); _colorMask = Load<Mask>("glColorMask"); _depthMask = Load<Flag>("glDepthMask");
        MaxTextureSize = Integer(MaxTextureSizeName);
    }

    private T Load<T>(string name) where T : Delegate
    {
        var address = _gl.GetProcAddress(name);
        if (address == IntPtr.Zero) throw new NotSupportedException($"Fonction OpenGL absente : {name}.");
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private static int New(Names gen) { var name = 0; gen(1, ref name); return name; }
    private static void Free(Names delete, ref int name) { if (name != 0) delete(1, ref name); name = 0; }
    public int NewBuffer() => New(_genBuffers);
    public int NewVertexArray() => New(_genArrays);
    public int NewTexture() => New(_genTextures);
    public int NewFramebuffer() => New(_genFramebuffers);
    public int NewRenderbuffer() => New(_genRenderbuffers);
    public void FreeBuffer(ref int name) => Free(_deleteBuffers, ref name);
    public void FreeVertexArray(ref int name) => Free(_deleteArrays, ref name);
    public void FreeTexture(ref int name) => Free(_deleteTextures, ref name);
    public void FreeFramebuffer(ref int name) => Free(_deleteFramebuffers, ref name);
    public void FreeRenderbuffer(ref int name) => Free(_deleteRenderbuffers, ref name);

    public int Integer(int name) { var value = 0; _getInteger(name, ref value); return value; }
    public void DepthMask(bool on) => _depthMask(on ? (byte)1 : (byte)0);
    public void ColorMask(bool on) { var v = on ? (byte)1 : (byte)0; _colorMask(v, v, v, v); }
    public int Uniform(int program, string name) => _uniform(program, name);
    public void UniformMatrix(int location, Matrix4x4 value) => _matrix(location, 1, 0, ref value);
    public void Attribute(int index, int size, int stride, int offset, bool perInstance)
    {
        EnableVertexAttribArray(index);
        _attrib(index, size, Float, 0, stride, offset);
        VertexAttribDivisor(index, perInstance ? 1 : 0);
    }
    public void DrawInstanced(int indices, int instances) => _elements(Triangles, indices, UnsignedShort, IntPtr.Zero, instances);

    public void Upload<T>(int target, ReadOnlySpan<T> data, int usage) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(data);
        var copy = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        try
        {
            Marshal.Copy(bytes.ToArray(), 0, copy, bytes.Length);
            _bufferData(target, bytes.Length, copy, usage);
        }
        finally { Marshal.FreeHGlobal(copy); }
    }

    public void TextureStorage(int internalFormat, int width, int height, int format, int type) =>
        _image(Texture2D, 0, internalFormat, width, height, 0, format, type, IntPtr.Zero);
    public void TexturePart(int x, int y, int width, int height, IntPtr rgba) =>
        _subImage(Texture2D, 0, x, y, width, height, Rgba, UnsignedByte, rgba);
    public byte[] Read(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { _readPixels(0, 0, width, height, Rgba, UnsignedByte, handle.AddrOfPinnedObject()); }
        finally { handle.Free(); }
        return pixels;
    }

    public int Program(string vertex, string fragment, params string[] attributes)
    {
        var header = _es ? "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2DShadow;\n" : "#version 330 core\n";
        var program = CreateProgram();
        foreach (var (kind, text) in new[] { (VertexShader, vertex), (FragmentShader, fragment) })
        {
            var shader = CreateShader(kind);
            // Les sources sont en ASCII : leur longueur en caractères est aussi leur longueur en octets.
            var source = Marshal.StringToHGlobalAnsi(header + text);
            try { var length = (header + text).Length; _source(shader, 1, ref source, ref length); }
            finally { Marshal.FreeHGlobal(source); }
            CompileShader(shader);
            var ok = 0;
            _getShader(shader, CompileStatus, ref ok);
            if (ok == 0) throw new InvalidOperationException("Compilation du programme graphique : " + Log(_shaderLog, shader));
            AttachShader(program, shader);
            DeleteShader(shader);
        }
        for (var i = 0; i < attributes.Length; i++) _bindAttrib(program, i, attributes[i]);
        LinkProgram(program);
        var linked = 0;
        _getProgram(program, LinkStatus, ref linked);
        if (linked == 0) throw new InvalidOperationException("Assemblage du programme graphique : " + Log(_programLog, program));
        return program;
    }

    private static string Log(GetLog read, int target)
    {
        var text = Marshal.AllocHGlobal(2048);
        try { var length = 0; read(target, 2048, ref length, text); return Marshal.PtrToStringAnsi(text, length); }
        finally { Marshal.FreeHGlobal(text); }
    }
}
