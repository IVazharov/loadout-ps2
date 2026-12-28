namespace Loadout.Bay;

/// <summary>
/// The PS2 a page's list was read from: the address it answered at and its console key
/// (<see cref="BayConsoleInfo.ConsoleKey"/>; null for a PS2 whose Loadout Bay gives none). A change made from that list goes
/// only to that PS2 (<see cref="CheckAsync"/>), as an app, a game or a settings file has the same name on two PS2s. It is made by a
/// name that says whether it knows OPL's partition: <see cref="Of(string, BayConsoleInfo?)"/> by a read, for whatever changes something, else
/// <see cref="WithoutOpl(string, string?)"/>.
/// </summary>
public sealed record ListedPs2
{
    private ListedPs2(string host, string? consoleKey, string? oplPartition) => (Host, ConsoleKey, OplPartition) = (host, consoleKey, oplPartition);

    public string Host { get; }

    public string? ConsoleKey { get; }

    /// <summary>
    /// The partition OPL used as the list was read, null where that isn't known. A connection <see cref="CheckAsync"/> let through writes nothing
    /// into OPL's partition once OPL uses another (<see cref="LoadoutBayClient.OplWas"/>): what the page shows, and asked about, is in the one it left.
    /// It is the same PS2 all the same.
    /// </summary>
    public string? OplPartition { get; }

    /// <summary>No PS2, as nothing was read from one: none passes for it but by connecting again.</summary>
    public static ListedPs2 None { get; } = new(string.Empty, null, null);

    /// <summary>The PS2 at <paramref name="host"/>, as <paramref name="info"/> tells of it.</summary>
    public static ListedPs2 Of(string host, BayConsoleInfo? info) => new(host, info?.ConsoleKey, info?.OplPartition);

    /// <summary>The same where a read keeps the two by themselves.</summary>
    public static ListedPs2 Of(string host, string? consoleKey, string? oplPartition) => new(host, consoleKey, oplPartition);

    /// <summary>
    /// Only which PS2 it is: to tell it from another, or for a connection that writes nothing into OPL's partition by an earlier read. A write of a
    /// page's made through it would go into whichever partition OPL uses by then, so each place that makes one says why it may (PagesHandOnTests has them all).
    /// </summary>
    public static ListedPs2 WithoutOpl(string host, string? consoleKey) => new(host, consoleKey, null);

    /// <summary>This PS2 for what goes by OPL's folders alone, into the partition OPL uses then.</summary>
    public ListedPs2 WithoutOpl() => new(Host, ConsoleKey, null);

    public bool Equals(ListedPs2? other) => other is not null && (Host, ConsoleKey) == (other.Host, other.ConsoleKey);

    public override int GetHashCode() => HashCode.Combine(Host, ConsoleKey);

    /// <summary>
    /// Asks the Loadout Bay at the end of <paramref name="bay"/>, a connection to <paramref name="host"/>, which PS2 it runs
    /// on, before the first change on that connection. The console key decides, so a PS2 that got another address passes. A
    /// list with a key never goes to a PS2 without one, nor the other way round, since neither can be told from another PS2;
    /// connecting again settles both. With no key on either side, as with a Loadout Bay that gives none, the address decides.
    /// </summary>
    /// <exception cref="OtherPs2Exception">It is another PS2, or may be one. Nothing was changed.</exception>
    /// <exception cref="LoadoutBayException">The connection was lost, or Loadout Bay couldn't say which PS2 it is where the list has a key.</exception>
    public async Task CheckAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(host);
        string? now;
        try
        {
            now = (await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)).ConsoleKey;
        }
        catch (LoadoutBayException ex) when (ex.Status != 0 && string.IsNullOrEmpty(ConsoleKey))
        {
            now = null;
        }

        if (Other(WithoutOpl(host, now)) is { } other)
        {
            throw other;
        }

        bay.OplWas = OplPartition is { Length: > 0 } was ? was : bay.OplWas;
    }

    /// <summary>A connection to <paramref name="host"/> for a change, once <see cref="CheckAsync"/> found this PS2 there.</summary>
    public async Task<LoadoutBayClient> ConnectAsync(string host, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        try
        {
            await CheckAsync(bay, host, cancellationToken).ConfigureAwait(false);
            return bay;
        }
        catch
        {
            bay.Dispose();
            throw;
        }
    }

    /// <summary>
    /// What a page says when <paramref name="now"/>, the PS2 another page shows or that answered, isn't this one, or can't be told
    /// from another (<see cref="CheckAsync"/>'s rule: the console key decides, not the address); null when it is this one.
    /// </summary>
    public OtherPs2Exception? Other(ListedPs2 now)
    {
        ArgumentNullException.ThrowIfNull(now);
        return Is(now.Host, now.ConsoleKey) ? null
            : new OtherPs2Exception(now.Host.Trim(), told: !string.IsNullOrEmpty(ConsoleKey) && !string.IsNullOrEmpty(now.ConsoleKey), now.ConsoleKey, ConsoleKey);
    }

    /// <summary>
    /// Whether <paramref name="now"/> may be this PS2: by the console key, or where one of the two has none, as a list from a Loadout Bay before 0.12, by the
    /// address. Only to read it again, to lead back to its list or to take back that nothing answered. Whatever changes something goes by <see cref="CheckAsync"/>.
    /// </summary>
    public bool MayBe(ListedPs2 now) => Other(now) is not { } other || (!other.Told && string.Equals(Host.Trim(), now.Host.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the PS2 with this key at this address is the one the list was read from (see <see cref="CheckAsync"/>).</summary>
    internal bool Is(string host, string? consoleKey) =>
        string.IsNullOrEmpty(ConsoleKey) && string.IsNullOrEmpty(consoleKey)
            ? string.Equals(Host.Trim(), host.Trim(), StringComparison.OrdinalIgnoreCase)
            : string.Equals(ConsoleKey, consoleKey, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A change wasn't made because the PS2 that answered isn't the one the page's list was read from, or can't be told from
/// another (<see cref="ListedPs2.CheckAsync"/>; <paramref name="told"/> false). Nothing on that PS2 was changed; connecting
/// again shows its own list. <paramref name="key"/> is the console key of the one that answered, <paramref name="meant"/> that of the list's.
/// </summary>
public sealed class OtherPs2Exception(string host, bool told, string? key = null, string? meant = null)
    : LoadoutBayException(HeadlineOf(host, told, key, meant) + ". " + DetailOf(host, told, key, meant))
{
    /// <summary>True when it is another PS2; false when it only may be one.</summary>
    public bool Told { get; } = told;

    /// <summary>The status's headline: "Bedroom answers at 192.168.1.20 now, not Living room" (<see cref="Ps2Texts.AnswersAt"/>).</summary>
    public string Headline { get; } = HeadlineOf(host, told, key, meant);

    /// <summary>The status's detail under <see cref="Headline"/>.</summary>
    public string Detail { get; } = DetailOf(host, told, key, meant);

    /// <summary>
    /// The detail in place of <see cref="Detail"/> where an install was held back: the Install page has neither a list of the PS2's nor a
    /// Connect, and Installed Games, which has both, shows the PS2 the install was for.
    /// </summary>
    public string InstallDetail { get; } = (told ? "Nothing was installed on it. "
        : "Loadout can't tell whether the PS2 at " + host + " is the one Installed Games shows, so nothing was installed on it. ") + ConnectThenInstall;

    /// <summary>The same where artwork was held back: the Artwork page has no Connect either.</summary>
    public string ArtworkDetail { get; } = (told ? "Nothing was sent to it. "
        : "Loadout can't tell whether the PS2 at " + host + " is the one Installed Games shows, so nothing was sent to it. ") + "Connect again on Installed Games, then send.";

    /// <summary>The same as why one game wasn't installed: "Another PS2 answers at 192.168.1.20 now. Connect again on Installed Games, then install".</summary>
    public string InstallReason => Headline + ". " + ConnectThenInstall.TrimEnd('.');

    private const string ConnectThenInstall = "Connect again on Installed Games, then install.";

    private static string HeadlineOf(string host, bool told, string? key, string? meant) => told ? Ps2Texts.AnswersAt(host, key, meant) : "This may be another PS2";

    private static string DetailOf(string host, bool told, string? key, string? meant) => told
        ? Ps2Texts.NothingChanged(key, meant)
        : "Loadout can't tell whether the PS2 at " + host + " is the one this list was read from, so nothing on it was changed. Connect again, then try again.";
}
