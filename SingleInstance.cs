using System.Diagnostics;
using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// Keeps to one Lostek window for each config folder: started again, as by opening a file with it
/// from Explorer, Lostek hands its files to the window that's already open and brings that to the
/// front, rather than opening another. A portable copy, with its own config folder, keeps to its
/// own window.
/// </summary>
/// <remarks>
/// The first Lostek on a folder holds a named mutex for as long as it runs. A later one finds the
/// mutex taken, finds that Lostek's window by asking each main window which folder it's for, and
/// sends it the files with WM_COPYDATA. A Lostek run as administrator keeps to a window of its own:
/// Windows won't let one that isn't send it messages.
/// </remarks>
internal static unsafe class SingleInstance
{
    /// <summary>
    /// Tells a WM_COPYDATA of files to open from any other WM_COPYDATA.
    /// </summary>
    private const nuint OpenFiles = 0x4C6F7374;

    /// <summary>
    /// How long a later Lostek waits for the first one's window, which may still be on its way when
    /// several files are opened from Explorer at once, each in a Lostek of its own.
    /// </summary>
    private const int WaitMilliseconds = 5000;

    /// <summary>
    /// The most a WM_COPYDATA of files is taken to hold, well past any real list of paths.
    /// </summary>
    private const uint MaxBytes = 1024 * 1024;

    // Owned by the first Lostek on a folder for as long as it runs, and let go by Windows as it
    // ends, which tells a later one waiting on it that it's gone.
    private static nint _mutex;

    // The files handed over, waiting to be opened once the WM_COPYDATA that brought them has returned.
    private static readonly Queue<string[]> Handed = [];

    /// <summary>
    /// Posted to the main window to open files handed over by another Lostek.
    /// </summary>
    public const uint WM_OPEN_HANDED = WM_APP + 5;

    /// <summary>
    /// Gets the message a main window's asked which config folder it's for, answered with
    /// <see cref="Key"/>; 0 while it's not ready for files, or not the one window for its folder.
    /// </summary>
    public static uint FolderMessage { get; } = Register("Lostek.ConfigFolder");

    /// <summary>
    /// Gets what this Lostek answers <see cref="FolderMessage"/> with: its folder's key once it's
    /// the one window for it and its window's made, and 0 until then.
    /// </summary>
    public static uint Answer => _ready && _takesFiles ? _key : 0;

    /// <summary>
    /// Gets whether there are files handed over waiting to be opened.
    /// </summary>
    public static bool HasHanded => Handed.Count > 0;

    private static uint _key;

    // Whether this Lostek takes files from later ones: it made the mutex, or found no window to
    // hand its own files to.
    private static bool _takesFiles;

    // Whether the main window's made, so files handed over can be queued for it.
    private static bool _ready;

    /// <summary>
    /// Works out a config folder's key, which names its mutex: the same for the same folder,
    /// whatever case it's written in or whether it ends in a backslash.
    /// </summary>
    /// <param name="folder">The config folder</param>
    /// <param name="elevated">Whether Lostek's run as administrator, which gets a key of its own</param>
    /// <returns>The key, never 0</returns>
    public static uint Key(string folder, bool elevated = false)
    {
        // FNV-1a, which is stable from run to run, unlike string.GetHashCode.
        uint hash = 2166136261;
        foreach (char c in Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant())
        {
            hash = (hash ^ c) * 16777619;
        }

        // As if the folder ended in a *, which no folder can.
        if (elevated) hash = (hash ^ '*') * 16777619;
        return hash == 0 ? 1 : hash;
    }

    /// <summary>
    /// Hands files to the Lostek already open on the same config folder, if there is one; if not,
    /// becomes that Lostek.
    /// </summary>
    /// <param name="args">The files to open, as given</param>
    /// <param name="folder">The config folder</param>
    /// <returns>True if another Lostek took them, so this one should end</returns>
    public static bool HandOff(string[] args, string folder)
    {
        if (!MakeMutex(folder, out bool first)) return false;
        if (first)
        {
            _takesFiles = true;
            return false;
        }

        // Made full here, against this Lostek's own current folder, which the other one doesn't share.
        string[] paths = FullPaths(args, Environment.CurrentDirectory);
        var clock = Stopwatch.StartNew();
        while (Left(clock) is > 0 and var left)
        {
            if (FindWindow(Math.Min(1000, left)) is { } window && Send(window, paths)) return true;

            // Got the mutex: the other one's ended without a window that could take files, so this
            // one takes over from it straight away.
            uint waited = WaitForSingleObject(_mutex, (uint)Math.Clamp(Left(clock), 0, 100));
            if (waited is WAIT_OBJECT_0 or WAIT_ABANDONED) break;
        }

        // The other one's gone, or never got as far as a window that could take files: go on alone,
        // and take files from later ones in its place.
        _takesFiles = true;
        return false;
    }

    /// <summary>
    /// Makes this Lostek the one window for its config folder, when single-instance has just been
    /// turned on, if no other Lostek is already.
    /// </summary>
    /// <param name="folder">The config folder</param>
    public static void Claim(string folder)
    {
        if (_mutex != 0) return;
        if (!MakeMutex(folder, out bool first)) return;
        if (first)
        {
            _takesFiles = true;
            return;
        }

        // Another one already is: let go, so turning it on again later can try again.
        CloseHandle(_mutex);
        _mutex = 0;
    }

    /// <summary>
    /// Says this Lostek's main window is made, so it can take files from later ones, if it's the
    /// one to. Files that come before it's shown wait in the queue until it is.
    /// </summary>
    public static void Ready() => _ready = true;

    /// <summary>
    /// Takes files from another Lostek, out of a WM_COPYDATA, and posts the main window
    /// <see cref="WM_OPEN_HANDED"/> to open them, so the other isn't kept waiting while they open.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    /// <param name="lParam">WM_COPYDATA's COPYDATASTRUCT</param>
    /// <returns>Whether it was files from another Lostek</returns>
    public static bool Receive(nint hwnd, nint lParam)
    {
        var data = (COPYDATASTRUCT*)lParam;
        if (data == null || data->dwData != OpenFiles) return false;

        // Any program can send one, so it's checked before it's read.
        if (data->cbData > MaxBytes || (data->cbData != 0 && data->lpData == null)) return false;

        string text = data->cbData == 0 ? "" : new string((char*)data->lpData, 0, (int)(data->cbData / sizeof(char)));
        Handed.Enqueue(Unpack(text));
        PostMessageW(hwnd, WM_OPEN_HANDED, 0, 0);
        return true;
    }

    /// <summary>
    /// Gets the next lot of files handed over, if any are waiting.
    /// </summary>
    public static string[]? NextHanded() => Handed.TryDequeue(out var paths) ? paths : null;

    /// <summary>
    /// Makes the paths given on a command line full, against the folder Lostek was started in. One
    /// that isn't a path at all is passed on as it is, to be reported by the Lostek that opens it.
    /// </summary>
    /// <param name="args">The paths</param>
    /// <param name="current">The folder they're relative to</param>
    /// <returns>The full paths</returns>
    public static string[] FullPaths(string[] args, string current)
    {
        var paths = new string[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            try
            {
                paths[i] = Path.GetFullPath(args[i], current);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                paths[i] = args[i];
            }
        }

        return paths;
    }

    /// <summary>
    /// Packs paths into one string to send, with nulls between, which no path can contain.
    /// </summary>
    public static string Pack(IEnumerable<string> paths) => string.Join('\0', paths);

    /// <summary>
    /// Unpacks paths packed by <see cref="Pack"/>.
    /// </summary>
    public static string[] Unpack(string text) => text.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Makes the mutex for this Lostek's config folder, owned if this is the first Lostek on it.
    /// </summary>
    /// <param name="folder">The config folder</param>
    /// <param name="first">Whether this Lostek made it, rather than finding it already there</param>
    /// <returns>Whether it could be made or opened</returns>
    private static bool MakeMutex(string folder, out bool first)
    {
        _key = Key(folder, IsUserAnAdmin() != 0);
        int error;
        fixed (char* name = $"Local\\Lostek-{_key:X8}")
        {
            // Read straight from Windows: SetLastError can't be used with runtime marshalling off.
            Marshal.SetLastSystemError(0);
            _mutex = CreateMutexW(null, 1, name);
            error = Marshal.GetLastSystemError();
        }

        first = error != ERROR_ALREADY_EXISTS;
        return _mutex != 0;
    }

    /// <summary>
    /// Gets how much of the wait for the first Lostek's window is left.
    /// </summary>
    /// <returns>The milliseconds left, 0 or less once it's up</returns>
    private static int Left(Stopwatch clock) => WaitMilliseconds - (int)clock.ElapsedMilliseconds;

    /// <summary>
    /// Finds the main window of the Lostek on the same config folder that's ready to take files.
    /// </summary>
    /// <param name="timeout">How long each window gets to answer, in milliseconds</param>
    /// <returns>The window; null if there isn't one yet</returns>
    private static nint? FindWindow(int timeout)
    {
        nint window = 0;
        fixed (char* frameClass = "Lostek.Main")
        {
            while ((window = FindWindowExW(0, window, frameClass, null)) != 0)
            {
                nint answer;
                if (SendMessageTimeoutW(window, FolderMessage, 0, 0, SMTO_BLOCK | SMTO_ABORTIFHUNG, (uint)timeout, &answer) != 0 && (uint)answer == _key) return window;
            }
        }

        return null;
    }

    /// <summary>
    /// Sends files to another Lostek's window, letting it come to the front.
    /// </summary>
    /// <remarks>
    /// The window's just answered, so it's working, and taking the files only queues them: the
    /// long timeout's so a window that's merely busy isn't given up on, which could leave the files
    /// opened by it late and by this Lostek as well. One that's stopped responding is given up on
    /// at once.
    /// </remarks>
    /// <returns>Whether it took them</returns>
    private static bool Send(nint window, string[] paths)
    {
        uint process;
        GetWindowThreadProcessId(window, &process);
        AllowSetForegroundWindow(process);

        string text = Pack(paths);
        fixed (char* chars = text)
        {
            var data = new COPYDATASTRUCT { dwData = OpenFiles, cbData = (uint)(text.Length * sizeof(char)), lpData = chars };
            nint taken;
            return SendMessageTimeoutW(window, WM_COPYDATA, 0, (nint)(&data), SMTO_BLOCK | SMTO_ABORTIFHUNG, 30000, &taken) != 0 && taken != 0;
        }
    }

    private static uint Register(string name)
    {
        fixed (char* chars = name)
        {
            return RegisterWindowMessageW(chars);
        }
    }
}
