using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.Persistence;

// The view models share the App's statics (StartOptions, the clipboard of errors), and there is one window's thread, as in Loadout.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Loadout.App;

/// <summary>
/// The window's thread, without a window: one STA thread with a dispatcher, on which every view model of these tests is made and used, as
/// Loadout's own are. <see cref="Run"/> starts a test there, and its awaits come back to it. What a view model throws into the dispatcher
/// fails the test it happened in.
/// </summary>
internal static class Ui
{
    private static readonly List<Exception> Thrown = [];
    private static readonly Lazy<Dispatcher> Window = new(Start);

    // Longer than the 60 seconds a test has while the window's thread goes on.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(90);
    private static bool _stuck;

    /// <summary>The tests' own folder, for everything Loadout would read or write of the user's.</summary>
    public static string Folder { get; private set; } = "";

    /// <summary>
    /// The scalings a page is laid out at, the usual ones of Windows: WPF draws each letter at whole pixels, so a text is wider at one than at another,
    /// and widest of all at 100 and 150 %.
    /// </summary>
    public static readonly double[] Scalings = [1, 1.25, 1.5, 1.75];

    /// <summary>The display's scaling a test lays out for: 100 % unless <see cref="AtEach"/> goes through others, never this PC's own.</summary>
    public static double Scaling { get; private set; } = 1;

    /// <summary>Before anything of Loadout runs, and of WPF, which asks for the display's scaling once.</summary>
    [ModuleInitializer]
    internal static void Begin()
    {
        // As for a program that knows of no scaling: Windows says 100 % to it, whatever the display is at.
        const nint Unaware = -1;
        SetProcessDpiAwarenessContext(Unaware);

        // The styles name fonts and pictures by where they are in the program, which is Loadout here and not the tests' runner: there WPF finds none of them, and
        // draws in Segoe UI.
        var runner = Assembly.GetEntryAssembly();
        Assembly.SetEntryAssembly(null);
        Application.ResourceAssembly = typeof(App).Assembly;
        Assembly.SetEntryAssembly(runner);
        Prepare();
    }

    // No folder of the user's, no search of the network, nothing in the shared temp folder.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Prepare()
    {
        // What a run that was stopped, or whose end was cut short, left behind; no run lasts two hours.
        foreach (var old in Directory.EnumerateDirectories(Path.GetTempPath(), "loadout-app-tests-*").Where(old => Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddHours(-2)))
        {
            Remove(old);
        }

        Folder = Directory.CreateTempSubdirectory("loadout-app-tests-").FullName;
        UserFolders.DocumentsForTests = Directory.CreateDirectory(Path.Combine(Folder, "Documents")).FullName;
        ErrorLog.PathOnDisk = Path.Combine(Folder, "errors.log");
        var temp = Directory.CreateDirectory(Path.Combine(Folder, "Temp")).FullName;
        Environment.SetEnvironmentVariable("TMP", temp);
        Environment.SetEnvironmentVariable("TEMP", temp);
        Environment.SetEnvironmentVariable("LOADOUT_NO_NETWORK_SEARCH", "1");
        StartOptions.Load([]);

        // WPF takes a page's values from its lists in the order it first heard of their properties: in Loadout of the row selected before the rows.
        _ = System.Windows.Controls.Primitives.Selector.SelectedItemProperty.Name;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Remove(Folder);
    }

    /// <summary>Deletes a folder of these tests; what something still holds goes with a later run.</summary>
    public static void Remove(string folder)
    {
        try
        {
            TempDirectory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Not from Begin: a thread it started would wait for it to end, and it for the thread.
    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            PassScalingsOn();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            // Only for its resources; never run, and it has no window.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources["AppTrack"] = Brushes.Gray;
            dispatcher.UnhandledException += (_, e) =>
            {
                Thrown.Add(e.Exception);
                e.Handled = true;
            };
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "The window's thread",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    // WPF gives a page's scaling to what comes under it later only in a program that follows each display's scaling. It looks up whether this is one at its
    // first window of any kind (here one that only gets messages, and goes at once), and is told so after that; HarnessTests sees it if that ever fails.
    private static void PassScalingsOn()
    {
        const nint MessagesOnly = -3;
        new HwndSource(new HwndSourceParameters("Scaling") { ParentWindow = MessagesOnly }).Dispose();
        var awareness = typeof(HwndTarget).GetProperty("ProcessDpiAwareness", BindingFlags.Static | BindingFlags.NonPublic);
        if (awareness is not null)
        {
            const int PerMonitor = 2;
            awareness.SetValue(null, Enum.ToObject(Nullable.GetUnderlyingType(awareness.PropertyType) ?? awareness.PropertyType, PerMonitor));
        }
    }

    public static bool IsHere => Window.Value.CheckAccess();

    /// <summary>Runs a test on the window's thread.</summary>
    public static async Task Run(Func<Task> test)
    {
        Assert.False(_stuck, "An earlier test left the window's thread waiting for ever: only the first test that failed so tells why.");
        var run = Window.Value.InvokeAsync(async () =>
        {
            Thrown.Clear();

            // A theme chosen on Settings stays with the application, and two themes under a page's own would hide the one it changes to.
            Application.Current.Resources.MergedDictionaries.Clear();
            await test().WaitAsync(TimeSpan.FromSeconds(60));
            await Idle();
            Assert.True(Thrown.Count == 0, "Thrown into the window's thread: " + string.Join(Environment.NewLine, Thrown));
            Assert.Empty(Application.Current.Windows);
            Assert.Empty(PresentationSource.CurrentSources.OfType<HwndSource>());
        }).Task.Unwrap();
        _stuck = !await Ends(run, Limit);
        Assert.False(_stuck, "The window's thread waits for something that never comes: in Loadout the window would hang.");
        await run;
        Remove(Path.Combine(Folder, "drives"));
    }

    /// <summary>
    /// Whether something on the window's thread ends in time, looked at from another thread: a limit that needed the window's thread to go
    /// on would never be reached by a test that holds it, and the whole run would hang.
    /// </summary>
    public static async Task<bool> Ends(Task run, TimeSpan limit) => await Task.WhenAny(run, Task.Delay(limit)).ConfigureAwait(false) == run;

    /// <summary>Something run on the window's thread from another one, for <see cref="Ends"/>'s own test.</summary>
    public static Task Post(Action holds) => Window.Value.InvokeAsync(holds).Task;

    /// <summary>
    /// Goes on with the window's work until something is so, without giving the test's own step back: what happens behind an open question,
    /// which is a loop of the dispatcher in Loadout too.
    /// </summary>
    public static void BehindAQuestion(Func<bool> so)
    {
        var frame = new DispatcherFrame();
        var ends = DateTime.UtcNow.AddSeconds(20);
        var look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
        look.Tick += (_, _) => frame.Continue = !so() && DateTime.UtcNow < ends;
        look.Start();
        Dispatcher.PushFrame(frame);
        look.Stop();
        Assert.True(so(), "It never came behind the question.");
    }

    /// <summary>A page, a panel or a text of no window, laid out for <see cref="Scaling"/>, with all that is or comes under it.</summary>
    public static T At<T>(T root)
        where T : Visual
    {
        VisualTreeHelper.SetRootDpi(root, new DpiScale(Scaling, Scaling));
        return root;
    }

    /// <summary>What a test looks at once it has come so far, laid out anew at each of the usual scalings, 100 % first.</summary>
    public static void AtEachNow(Action look)
    {
        Assert.True(IsHere);
        foreach (var scaling in Scalings)
        {
            Scaling = scaling;
            try
            {
                look();
            }
            finally
            {
                Scaling = 1;
            }
        }
    }

    /// <summary>A test of what fits, run whole at each of the usual scalings, 100 % first; <paramref name="scalings"/> for others.</summary>
    public static async Task AtEach(Func<Task> test, params double[] scalings)
    {
        foreach (var scaling in scalings.Length == 0 ? Scalings : scalings)
        {
            Scaling = scaling;
            try
            {
                await Run(test);
            }
            catch (Exception ex) when (ex is Xunit.Sdk.XunitException)
            {
                Assert.Fail("At " + (scaling * 100) + " %: " + ex.Message + Environment.NewLine + ex.StackTrace);
            }
            finally
            {
                Scaling = 1;
            }
        }
    }

    public static Task AtEach(Action test, params double[] scalings) => AtEach(
        () =>
        {
            test();
            return Task.CompletedTask;
        },
        scalings);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDpiAwarenessContext(nint value);

    public static Task Run(Action test) => Run(() =>
    {
        test();
        return Task.CompletedTask;
    });

    /// <summary>What the dispatcher has caught in this test so far, taken: the test expects it.</summary>
    public static IReadOnlyList<Exception> TakeThrown()
    {
        List<Exception> taken = [.. Thrown];
        Thrown.Clear();
        return taken;
    }

    /// <summary>Once everything asked for so far has run on the window's thread, its later work included.</summary>
    public static async Task Idle() => await Window.Value.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>
    /// Waits until something is so, for up to 20 seconds, and then for what the window still has to do: a command is over only after what it shows
    /// last, and the same command pressed in between would wait behind it, so the next step would look at a page where nothing has begun.
    /// </summary>
    public static async Task Until(Func<bool> so, [CallerArgumentExpression(nameof(so))] string what = "")
    {
        for (var i = 0; !so(); i++)
        {
            Assert.True(i < 1000, "It never came to: " + what);
            await Task.Delay(20);
        }

        await Idle();
    }
}
