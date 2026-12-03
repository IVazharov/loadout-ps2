namespace Loadout.Setup;

/// <summary>
/// A question PS2 Setup asks before it writes to the PS2 (Appendix B of the spec), for the App's QuestionDialog: its
/// title, its body, one item per change, the confirm and cancel buttons' labels (with their access keys, "_Save"), whether
/// it is a warning, and whether Cancel is the default button. Shared by the OPL tab, the Start-up menu tab and Restore.
/// </summary>
public sealed record SetupQuestion(
    string Title,
    string Body,
    IReadOnlyList<string> Items,
    string Confirm,
    string Cancel,
    bool Warn,
    bool CancelIsDefault);
