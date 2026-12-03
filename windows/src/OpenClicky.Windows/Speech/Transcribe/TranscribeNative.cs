// transcribe.cpp's C API (include/transcribe.h of release 0.5.2, MIT, handy-computer/transcribe.cpp), bound by function
// pointers read from the bundled transcribe.dll (no global DllImport resolver). Used only inside the helper process.
//
// Safety: the library's version and public-ABI digest (contract.json) must be the ones this file was written against,
// and every struct declared here is checked against the library's own sizeof before the first call. A mismatch refuses
// to start instead of passing a wrongly laid-out struct to native code.

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Windows.Speech.Transcribe;

internal static unsafe class TranscribeNative
{
    // MARK: Constants (transcribe.h)

    public const int Ok = 0;
    public const int ErrAborted = 13;
    public const int ErrOom = 7;
    public const int ErrBackend = 8;

    public const int BackendAuto = 0;
    public const int BackendCpu = 1;
    public const int BackendVulkan = 3;

    public const uint MaskCpu = 0x1;
    public const uint MaskVulkan = 0x4;

    public const int DeviceTypeCpu = 0;
    public const int DeviceTypeGpu = 1;
    public const int DeviceTypeIgpu = 2;

    public const int SlotStream = 1;
    public const uint ExtKindVoxtralRealtimeStream = 0x54535256; // 'VRST'

    public const int StreamFinished = 2;

    // transcribe_abi_struct ids.
    private const int AbiModelLoadParams = 0, AbiSessionParams = 1, AbiRunParams = 2, AbiStreamParams = 3, AbiTimings = 5,
        AbiStreamUpdate = 9, AbiStreamText = 10, AbiExt = 12, AbiDeviceInfo = 13, AbiBackendInitParams = 15;

    // MARK: Structs (field for field as in transcribe.h; bool is one byte)

    [StructLayout(LayoutKind.Sequential)]
    public struct ModelLoadParams
    {
        public ulong StructSize;
        public int Backend;
        public nint Device;
        public byte NoMmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SessionParams
    {
        public ulong StructSize;
        public int Threads;
        public int KvType;
        public int ContextTokens;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RunParams
    {
        public ulong StructSize;
        public int Task;
        public int Timestamps;
        public int Pnc;
        public int Itn;
        public int Diarize;
        public nint Language;
        public nint TargetLanguage;
        public byte KeepSpecialTags;
        public nint Family;
        public int SpecKDrafts;
        public nint Vocabulary;
        public int VocabularyCount;
        public nint Prompt;
        public nint Prefix;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Ext
    {
        public ulong Size;
        public uint Kind;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VoxtralRealtimeStreamExt
    {
        public Ext Ext;
        public int DelayTokens;
        public int MinDecodeIntervalMs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StreamParams
    {
        public ulong StructSize;
        public nint Family;
        public int CommitPolicy;
        public uint StablePrefixAgreement;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StreamUpdate
    {
        public ulong StructSize;
        public byte ResultChanged;
        public byte IsFinal;
        public int Revision;
        public long InputReceivedMs;
        public long AudioCommittedMs;
        public long BufferedMs;
        public byte CommittedChanged;
        public byte TentativeChanged;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StreamText
    {
        public ulong StructSize;
        public nint FullText;
        public ulong FullTextBytes;
        public nint CommittedText;
        public ulong CommittedTextBytes;
        public nint TentativeText;
        public ulong TentativeTextBytes;
        public ulong RawTentativeStartBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceInfo
    {
        public ulong StructSize;
        public nint Name;
        public nint Description;
        public nint Kind;
        public nint DeviceId;
        public ulong MemoryTotal;
        public ulong MemoryFree;
        public int DeviceType;
        public nint DeviceUuid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BackendInitParams
    {
        public ulong StructSize;
        public nint ArtifactDir;
        public uint AllowedBackends;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Timings
    {
        public ulong StructSize;
        public float LoadMs;
        public float MelMs;
        public float EncodeMs;
        public float DecodeMs;
    }

    // MARK: Functions

    public static delegate* unmanaged[Cdecl]<int, nint> StatusString;
    public static delegate* unmanaged[Cdecl]<nint> VersionFn;
    public static delegate* unmanaged[Cdecl]<nint> VersionCommitFn;
    public static delegate* unmanaged[Cdecl]<int, nuint> AbiStructSize;
    public static delegate* unmanaged[Cdecl]<BackendInitParams*, void> BackendInitParamsInit;
    public static delegate* unmanaged[Cdecl]<BackendInitParams*, int> InitBackendsEx;
    public static delegate* unmanaged[Cdecl]<int> DeviceCount;
    public static delegate* unmanaged[Cdecl]<int, nint> DeviceGet;
    public static delegate* unmanaged[Cdecl]<DeviceInfo*, void> DeviceInfoInit;
    public static delegate* unmanaged[Cdecl]<nint, DeviceInfo*, int> DeviceGetInfo;
    public static delegate* unmanaged[Cdecl]<ModelLoadParams*, void> ModelLoadParamsInit;
    public static delegate* unmanaged[Cdecl]<byte*, ModelLoadParams*, nint*, int> ModelLoadFile;
    public static delegate* unmanaged[Cdecl]<nint, void> ModelFree;
    public static delegate* unmanaged[Cdecl]<nint, nint> ModelDevice;
    public static delegate* unmanaged[Cdecl]<nint, int, uint, byte> ModelAcceptsExtKind;
    public static delegate* unmanaged[Cdecl]<SessionParams*, void> SessionParamsInit;
    public static delegate* unmanaged[Cdecl]<nint, SessionParams*, nint*, int> SessionInit;
    public static delegate* unmanaged[Cdecl]<nint, void> SessionFree;
    public static delegate* unmanaged[Cdecl]<nint, nint, nint, void> SetAbortCallback;
    public static delegate* unmanaged[Cdecl]<RunParams*, void> RunParamsInit;
    public static delegate* unmanaged[Cdecl]<nint, float*, int, RunParams*, int> Run;
    public static delegate* unmanaged[Cdecl]<nint, nint> FullText;
    public static delegate* unmanaged[Cdecl]<nint, byte> WasTruncated;
    public static delegate* unmanaged[Cdecl]<StreamParams*, void> StreamParamsInit;
    public static delegate* unmanaged[Cdecl]<VoxtralRealtimeStreamExt*, void> VoxtralRealtimeStreamExtInit;
    public static delegate* unmanaged[Cdecl]<StreamUpdate*, void> StreamUpdateInit;
    public static delegate* unmanaged[Cdecl]<StreamText*, void> StreamTextInit;
    public static delegate* unmanaged[Cdecl]<nint, StreamText*, int> StreamGetText;
    public static delegate* unmanaged[Cdecl]<nint, RunParams*, StreamParams*, int> StreamBegin;
    public static delegate* unmanaged[Cdecl]<nint, float*, int, StreamUpdate*, int> StreamFeed;
    public static delegate* unmanaged[Cdecl]<nint, StreamUpdate*, int> StreamFinalize;
    public static delegate* unmanaged[Cdecl]<nint, void> StreamReset;
    public static delegate* unmanaged[Cdecl]<nint, int> StreamGetState;

    private static nint library;

    /// <summary>
    /// Loads the bundle in <paramref name="folder"/> (contract checked, library loaded, structs checked, backends
    /// registered: the processor always, Vulkan when the PC has a working driver). Throws, in French, when it cannot.
    /// </summary>
    public static void Initialize(string folder)
    {
        if (library != 0) return;
        CheckContract(folder);
        if (OperatingSystem.IsWindows())
        {
            // ggml.dll and ggml-base.dll sit beside transcribe.dll; this process exists only for the engine.
            SetDllDirectoryW(folder);
        }
        var path = Path.Combine(folder, OperatingSystem.IsWindows() ? TranscribeCppEngineFacts.LibraryFileName : "libtranscribe.so");
        if (!NativeLibrary.TryLoad(path, out library))
            throw new InvalidOperationException("Le moteur transcribe.cpp n’a pas pu être chargé (bibliothèque absente ou incompatible).");
        Bind();
        var version = Utf8(VersionFn());
        if (version != TranscribeCppEngineFacts.Version)
            throw new InvalidOperationException($"Version du moteur inattendue : {version} au lieu de {TranscribeCppEngineFacts.Version}.");
        CheckStructSizes();

        var bytes = Utf8Z(folder);
        fixed (byte* dir = bytes)
        {
            BackendInitParams init;
            BackendInitParamsInit(&init);
            init.ArtifactDir = (nint)dir;
            init.AllowedBackends = MaskCpu | MaskVulkan;
            var status = InitBackendsEx(&init);
            if (status != Ok) throw new InvalidOperationException("Aucun processeur de calcul utilisable par transcribe.cpp : " + Describe(status));
        }
    }

    public static string Version => Utf8(VersionFn());

    public static string Commit => Utf8(VersionCommitFn());

    private static void CheckContract(string folder)
    {
        var contractPath = Path.Combine(folder, "contract.json");
        if (!File.Exists(contractPath)) throw new InvalidOperationException("Le moteur transcribe.cpp est absent de cette installation.");
        using var contract = JsonDocument.Parse(File.ReadAllBytes(contractPath));
        var version = contract.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        var hash = contract.RootElement.TryGetProperty("header_hash", out var h) ? h.GetString() : null;
        if (version != TranscribeCppEngineFacts.Version || hash != TranscribeCppEngineFacts.HeaderHash)
            throw new InvalidOperationException($"Moteur transcribe.cpp incompatible ({version}, {hash}).");
    }

    private static void CheckStructSizes()
    {
        (int Id, int Size, string Name)[] expected =
        [
            (AbiModelLoadParams, sizeof(ModelLoadParams), "model_load_params"),
            (AbiSessionParams, sizeof(SessionParams), "session_params"),
            (AbiRunParams, sizeof(RunParams), "run_params"),
            (AbiStreamParams, sizeof(StreamParams), "stream_params"),
            (AbiTimings, sizeof(Timings), "timings"),
            (AbiStreamUpdate, sizeof(StreamUpdate), "stream_update"),
            (AbiStreamText, sizeof(StreamText), "stream_text"),
            (AbiExt, sizeof(Ext), "ext"),
            (AbiDeviceInfo, sizeof(DeviceInfo), "device_info"),
            (AbiBackendInitParams, sizeof(BackendInitParams), "backend_init_params"),
        ];
        foreach (var (id, size, name) in expected)
        {
            var native = (int)AbiStructSize(id);
            if (native != size) throw new InvalidOperationException($"Interface du moteur incompatible ({name} : {native} octets, {size} attendus).");
        }
    }

    private static void Bind()
    {
        StatusString = (delegate* unmanaged[Cdecl]<int, nint>)Export("transcribe_status_string");
        VersionFn = (delegate* unmanaged[Cdecl]<nint>)Export("transcribe_version");
        VersionCommitFn = (delegate* unmanaged[Cdecl]<nint>)Export("transcribe_version_commit");
        AbiStructSize = (delegate* unmanaged[Cdecl]<int, nuint>)Export("transcribe_abi_struct_size");
        BackendInitParamsInit = (delegate* unmanaged[Cdecl]<BackendInitParams*, void>)Export("transcribe_backend_init_params_init");
        InitBackendsEx = (delegate* unmanaged[Cdecl]<BackendInitParams*, int>)Export("transcribe_init_backends_ex");
        DeviceCount = (delegate* unmanaged[Cdecl]<int>)Export("transcribe_device_count");
        DeviceGet = (delegate* unmanaged[Cdecl]<int, nint>)Export("transcribe_device_get");
        DeviceInfoInit = (delegate* unmanaged[Cdecl]<DeviceInfo*, void>)Export("transcribe_device_info_init");
        DeviceGetInfo = (delegate* unmanaged[Cdecl]<nint, DeviceInfo*, int>)Export("transcribe_device_get_info");
        ModelLoadParamsInit = (delegate* unmanaged[Cdecl]<ModelLoadParams*, void>)Export("transcribe_model_load_params_init");
        ModelLoadFile = (delegate* unmanaged[Cdecl]<byte*, ModelLoadParams*, nint*, int>)Export("transcribe_model_load_file");
        ModelFree = (delegate* unmanaged[Cdecl]<nint, void>)Export("transcribe_model_free");
        ModelDevice = (delegate* unmanaged[Cdecl]<nint, nint>)Export("transcribe_model_device");
        ModelAcceptsExtKind = (delegate* unmanaged[Cdecl]<nint, int, uint, byte>)Export("transcribe_model_accepts_ext_kind");
        SessionParamsInit = (delegate* unmanaged[Cdecl]<SessionParams*, void>)Export("transcribe_session_params_init");
        SessionInit = (delegate* unmanaged[Cdecl]<nint, SessionParams*, nint*, int>)Export("transcribe_session_init");
        SessionFree = (delegate* unmanaged[Cdecl]<nint, void>)Export("transcribe_session_free");
        SetAbortCallback = (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)Export("transcribe_set_abort_callback");
        RunParamsInit = (delegate* unmanaged[Cdecl]<RunParams*, void>)Export("transcribe_run_params_init");
        Run = (delegate* unmanaged[Cdecl]<nint, float*, int, RunParams*, int>)Export("transcribe_run");
        FullText = (delegate* unmanaged[Cdecl]<nint, nint>)Export("transcribe_full_text");
        WasTruncated = (delegate* unmanaged[Cdecl]<nint, byte>)Export("transcribe_was_truncated");
        StreamParamsInit = (delegate* unmanaged[Cdecl]<StreamParams*, void>)Export("transcribe_stream_params_init");
        VoxtralRealtimeStreamExtInit = (delegate* unmanaged[Cdecl]<VoxtralRealtimeStreamExt*, void>)Export("transcribe_voxtral_realtime_stream_ext_init");
        StreamUpdateInit = (delegate* unmanaged[Cdecl]<StreamUpdate*, void>)Export("transcribe_stream_update_init");
        StreamTextInit = (delegate* unmanaged[Cdecl]<StreamText*, void>)Export("transcribe_stream_text_init");
        StreamGetText = (delegate* unmanaged[Cdecl]<nint, StreamText*, int>)Export("transcribe_stream_get_text");
        StreamBegin = (delegate* unmanaged[Cdecl]<nint, RunParams*, StreamParams*, int>)Export("transcribe_stream_begin");
        StreamFeed = (delegate* unmanaged[Cdecl]<nint, float*, int, StreamUpdate*, int>)Export("transcribe_stream_feed");
        StreamFinalize = (delegate* unmanaged[Cdecl]<nint, StreamUpdate*, int>)Export("transcribe_stream_finalize");
        StreamReset = (delegate* unmanaged[Cdecl]<nint, void>)Export("transcribe_stream_reset");
        StreamGetState = (delegate* unmanaged[Cdecl]<nint, int>)Export("transcribe_stream_get_state");
    }

    private static nint Export(string name) =>
        NativeLibrary.TryGetExport(library, name, out var address) ? address
            : throw new InvalidOperationException($"Fonction absente du moteur transcribe.cpp : {name}.");

    /// <summary>The status's name and description, for a log line or an error.</summary>
    public static string Describe(int status) => $"{Utf8(StatusString(status))} ({status})";

    public static string Utf8(nint text) => text == 0 ? "" : Marshal.PtrToStringUTF8(text) ?? "";

    public static string Utf8(nint text, ulong bytes) =>
        text == 0 || bytes == 0 ? "" : Encoding.UTF8.GetString((byte*)text, checked((int)bytes));

    /// <summary>UTF-8 with its terminating zero.</summary>
    public static byte[] Utf8Z(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectoryW(string pathName);
}
