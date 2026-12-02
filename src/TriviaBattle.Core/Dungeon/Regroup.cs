namespace TriviaBattle.Core.Dungeon;

/// <summary>What a party is getting back together after, which says what they go on to together (<see cref="Regroup"/>).</summary>
public enum RegroupAfter
{
    /// <summary>A floor's boss, when some of the party earned a floor reward (<see cref="DungeonRun.OpenRewards"/>): they
    /// arrive on the next floor together, the game's opening played again (beat "enter": they run in under FLOOR N).</summary>
    FloorRewards,

    /// <summary>A mini game between two rooms (<see cref="DungeonRun.StartMinigames"/>), each their own go and any prize
    /// won picked: they're back to the fight together, the next monster on every screen at once.</summary>
    Minigame,

    /// <summary>The room behind a fork's door (<see cref="DungeonRun.ForksDue"/>), each their own go and any reward won
    /// picked: the boss makes its entrance on every screen at once, then its first questions.</summary>
    ForkRoom,
}

/// <summary>
/// A party getting back together after its members went their own ways for a while (<see cref="RegroupAfter"/>): a
/// floor's rewards, a mini game, or the room behind a fork's door. Each does their part (plays their go, picks a reward
/// they won) while the ones done wait for the rest (a waiting screen), and once the last is done the whole party goes on
/// together, every screen at the same moment, so they all meet the next monster (or floor, or boss) at once. Everyone in it
/// is away from the fight until then (<see cref="Adventurer.IsAway"/>): their question and hourglass wait, and the arcade
/// clock stops. A party of one never regroups: a solo player goes on when they're done, as before. Not thread-safe; the
/// engine is only ever called by one thread at a time.
/// </summary>
public sealed class Regroup
{
    public Regroup(string partyId, int floor, RegroupAfter after, IReadOnlyList<string> members, DateTimeOffset startedAt)
    {
        PartyId = partyId;
        Floor = floor;
        After = after;
        Members = members;
        StartedAt = startedAt;
    }

    public string PartyId { get; }

    /// <summary>The floor they go on to: the next one after its rewards, or the one they're on.</summary>
    public int Floor { get; }

    public RegroupAfter After { get; }

    /// <summary>
    /// Everyone going on together (answer owner ids): the ones who went their own ways, but not anyone out of lives, or
    /// away at the time for something else (they come back when that's over, as usual).
    /// </summary>
    public IReadOnlyList<string> Members { get; }

    /// <summary>When it began (the boss died, the mini game or the room started); a reward picked since was won in it.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>
    /// When the party goes on together: set once the last of them is done (after a pick, when its own moment has played).
    /// Null while anyone's still busy.
    /// </summary>
    public DateTimeOffset? ArrivesAt { get; private set; }

    /// <summary>They've gone on (<see cref="ArrivesAt"/> passed): after a floor's rewards the arrival is playing until <see cref="EndsAt"/>.</summary>
    public bool Arrived { get; private set; }

    /// <summary>When everyone's back in the fight (null until they've gone on): the arrival's end, or at once.</summary>
    public DateTimeOffset? EndsAt { get; private set; }

    /// <summary>Everyone's done: the party goes on at <paramref name="arrivesAt"/>.</summary>
    public void Ready(DateTimeOffset arrivesAt) => ArrivesAt = arrivesAt;

    /// <summary>They go on: anything played first lasts <paramref name="seconds"/> (the opening's length after a floor's rewards, else none).</summary>
    public void Arrive(double seconds)
    {
        Arrived = true;
        EndsAt = ArrivesAt!.Value + TimeSpan.FromSeconds(Math.Max(0, seconds));
    }
}
