using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Input;
using Loadout.Cards;
using IComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Loadout.App;

/// <summary>
/// Saves dragged out of the list to File Explorer, as WPF's <see cref="DragDrop.DoDragDrop"/> drags them, but with a data object
/// that offers Windows' asynchronous drop (<c>IDataObjectAsyncCapability</c>, Core's <see cref="AsyncDrop"/>; Tester I's I1):
/// File Explorer then copies the files on its own thread, its "Replace or Skip Files" question too, and the drag ends at the
/// drop, so Loadout never waits for that question. WPF's data object is sealed and its own drag passes only it to Windows, so
/// the drag is Windows' own <c>DoDragDrop</c>, with WPF's data object inside (any WPF drop target reads it as before) and
/// WPF's state of a drag set around it, as WPF's does.
/// </summary>
internal static class SaveDragOut
{
    private const int DragDropDrop = 0x00040100;
    private const int DragDropCancel = 0x00040101;
    private const int DragDropUseDefaultCursors = 0x00040102;
    private const int LeftButton = 0x1;
    private const int RightButton = 0x2;
    private const int MiddleButton = 0x10;

    // WPF's flag of a drag under way, which its own drag sets around Windows' DoDragDrop; none if a later WPF hasn't it.
    private static readonly PropertyInfo? InDragDrop =
        typeof(InputManager).GetProperty("InDragDrop", BindingFlags.Instance | BindingFlags.NonPublic) is { PropertyType: var type, CanWrite: true } property && type == typeof(bool) ? property : null;

    // 1 once Logs was told that this WPF has no such flag (Minor 6 of round 10b's review), so an update of .NET shows it.
    private static int _toldNoFlag;

    /// <summary>
    /// Drags <paramref name="data"/>, copied only. Gives whether it was dropped, and what the drop target says of its copy on
    /// its own thread: whether it started it, before the drag was over or after, and when it ended. Tells
    /// <paramref name="log"/> once a session when this WPF has no flag of a drag under way to set.
    /// </summary>
    public static (bool Dropped, AsyncDrop Drop) Drag(DataObject data, DragDropEffects allowed, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(log);
        if (InDragDrop is null && Interlocked.Exchange(ref _toldNoFlag, 1) == 0)
        {
            log("Saves dragged out: this version of WPF has no InputManager.InDragDrop, so Loadout can't tell WPF a drag is under way. The drag works; only WPF's mouse state right after a drag may be off.");
        }

        var drop = new AsyncDrop();
        var input = InputManager.Current;
        InDragDrop?.SetValue(input, true);
        int result;
        int effect;
        try
        {
            result = NativeMethods.DoDragDrop(new AsyncDataObject(data, drop), new DropSource(), (int)allowed, out effect);
        }
        finally
        {
            InDragDrop?.SetValue(input, false);
        }

        // A target that started its copy has the drop, whatever it answered meanwhile.
        return (drop.Started || (result == DragDropDrop && effect != 0), drop);
    }

    // As WPF's drag source: Esc or a second mouse button pressed stops the drag, letting every button go drops, and Windows'
    // cursors show.
    private sealed class DropSource : IDropSource
    {
        public int QueryContinueDrag(int escapePressed, int keyState)
        {
            var down = ((keyState & LeftButton) != 0 ? 1 : 0) + ((keyState & MiddleButton) != 0 ? 1 : 0) + ((keyState & RightButton) != 0 ? 1 : 0);
            return escapePressed != 0 || down >= 2 ? DragDropCancel
                : down == 0 ? DragDropDrop
                : 0;
        }

        public int GiveFeedback(int effect) => DragDropUseDefaultCursors;
    }

    // WPF's data object as Windows sees it, and what the drop target says of its copy on its own thread.
    private sealed class AsyncDataObject(IComDataObject inner, AsyncDrop drop) : IComDataObject, IDataObjectAsyncCapability
    {
        public AsyncDataObject(DataObject data, AsyncDrop drop)
            : this((IComDataObject)data, drop)
        {
        }

        public int DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection) => inner.DAdvise(ref pFormatetc, advf, adviseSink, out connection);

        public void DUnadvise(int connection) => inner.DUnadvise(connection);

        public int EnumDAdvise(out IEnumSTATDATA? enumAdvise) => inner.EnumDAdvise(out enumAdvise);

        public IEnumFORMATETC EnumFormatEtc(DATADIR direction) => inner.EnumFormatEtc(direction);

        public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) => inner.GetCanonicalFormatEtc(ref formatIn, out formatOut);

        public void GetData(ref FORMATETC format, out STGMEDIUM medium) => inner.GetData(ref format, out medium);

        public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => inner.GetDataHere(ref format, ref medium);

        public int QueryGetData(ref FORMATETC format) => inner.QueryGetData(ref format);

        // File Explorer says its copy on its own thread ended by setting the effect it performed, never by EndOperation
        // (Tester K's K1); WPF's data object refuses the format as before.
        public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release)
        {
            drop.SetData(DataFormats.GetDataFormat((ushort)formatIn.cfFormat).Name);
            inner.SetData(ref formatIn, ref medium, release);
        }

        public void SetAsyncMode(bool doOpAsync) => drop.AsyncMode = doOpAsync;

        public void GetAsyncMode(out bool isOpAsync) => isOpAsync = drop.AsyncMode;

        public void StartOperation(IBindCtx? reserved) => drop.Start();

        public void InOperation(out bool inAsyncOp) => inAsyncOp = drop.InOperation;

        public void EndOperation(int result, IBindCtx? reserved, int effects) => drop.End();
    }

    // Windows' IDropSource (oleidl.h).
    [ComImport]
    [Guid("00000121-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropSource
    {
        [PreserveSig]
        int QueryContinueDrag(int escapePressed, int keyState);

        [PreserveSig]
        int GiveFeedback(int effect);
    }

    // Windows' IDataObjectAsyncCapability (shldisp.h), in its order: SetAsyncMode, GetAsyncMode, StartOperation, InOperation, EndOperation.
    [ComImport]
    [Guid("3D8B0590-F691-11d2-8EA9-006097DF5BD4")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataObjectAsyncCapability
    {
        void SetAsyncMode([MarshalAs(UnmanagedType.Bool)] bool doOpAsync);

        void GetAsyncMode([MarshalAs(UnmanagedType.Bool)] out bool isOpAsync);

        void StartOperation(IBindCtx? reserved);

        void InOperation([MarshalAs(UnmanagedType.Bool)] out bool inAsyncOp);

        void EndOperation(int result, IBindCtx? reserved, int effects);
    }

    private static class NativeMethods
    {
        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int DoDragDrop(IComDataObject dataObject, IDropSource dropSource, int allowedEffects, out int effect);
    }
}
