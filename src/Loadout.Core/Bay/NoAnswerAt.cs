using System.Collections.Concurrent;

namespace Loadout.Bay;

/// <summary>
/// That a read of a page got no answer from the PS2 at an address: it wasn't reached, ended the connection or let the time go by. The page then asks nothing more there
/// by itself, on a game selected or as it is opened again, as each connection that a PS2 at work refuses brings another PC's install nearer its end, which comes at
/// about 95 of them. It is over once Loadout Bay answered the greeting of any connection to that address, whichever page or job made it.
/// </summary>
public sealed class NoAnswerAt
{
    // How many greetings were answered at each address since Loadout started: counted where they are, so that no page or job has to tell the others.
    private static readonly ConcurrentDictionary<string, long> Answers = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _host;
    private readonly long _answers;

    private NoAnswerAt(string host) => (_host, _answers) = (host, Answers.GetValueOrDefault(host));

    /// <summary>What a page keeps of a read that failed; null where the PS2 answered, if only to refuse it.</summary>
    public static NoAnswerAt? After(LoadoutBayException failure, string host)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(host);
        return failure.Unreachable || failure.NoAnswer ? new NoAnswerAt(host.Trim()) : null;
    }

    /// <summary>Whether that still holds at <paramref name="host"/>, the address a page would ask now: not at another one, nor after an answer.</summary>
    public bool Stands(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return string.Equals(_host, host.Trim(), StringComparison.OrdinalIgnoreCase) && Answers.GetValueOrDefault(_host) == _answers;
    }

    /// <summary>Loadout Bay answered a greeting at <paramref name="host"/>.</summary>
    internal static void Answered(string host) => Answers.AddOrUpdate(host.Trim(), 1, (_, answers) => answers + 1);
}
