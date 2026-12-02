namespace TriviaBattle.Core.Dungeon;

/// <summary>
/// The moments Q.U.E.R.I.E. (the dungeon's host) has something to say about at a station (<see cref="Querie"/> decides
/// when). Each has its own lines in config/querie.json, under these names in camelCase ("wrongStreak").
/// </summary>
public enum QuerieMoment
{
    /// <summary>A wrong answer.</summary>
    Wrong,

    /// <summary>The hourglass ran out, or they answered (right or wrong) in its last seconds.</summary>
    Slow,

    /// <summary>Wrong (or too slow) several times in a row: a big moment.</summary>
    WrongStreak,

    /// <summary>A right answer while they're safe: rarely remarked on.</summary>
    RightSafe,

    /// <summary>A right answer with death getting closer (hurt, a boss, deep down): sarcastic enthusiasm.</summary>
    RightUneasy,

    /// <summary>A right answer with death close (badly hurt, the last life, a boss): sarcastic enthusiasm, laid on thick.</summary>
    RightDoomed,

    /// <summary>Downed to their last life: a big moment.</summary>
    LastLife,

    /// <summary>In a party: the others got theirs right and this one didn't. A big moment the whole party hears.</summary>
    OddOneOut,

    /// <summary>In a party: right while the others flounder.</summary>
    Carrying,

    /// <summary>Downed in a party (not on their last life): a big moment the whole party hears.</summary>
    DownedInParty,

    /// <summary>A race or a team battle: a rival is a floor (or more) ahead.</summary>
    BehindRival,

    // Mini games (Querie.ReactToMinigame): just for the player, as everyone plays their own go.

    /// <summary>A mini game opens (its intro): now and then.</summary>
    MinigameStart,

    /// <summary>A miss in a mini game (the needle off the mark, a wrong rune): now and then.</summary>
    MinigameMiss,

    /// <summary>A mini game won: always.</summary>
    MinigameWon,

    /// <summary>A mini game lost (out of time, the wrong chest, the last strike): always.</summary>
    MinigameLost,

    /// <summary>The pop quiz opens: his own kind of game. Now and then, like any other.</summary>
    PopQuizStart,

    /// <summary>A right answer in the pop quiz: now and then.</summary>
    PopQuizRight,

    /// <summary>A wrong answer in the pop quiz ({answer}: the right one): always.</summary>
    PopQuizWrong,

    /// <summary>The pop quiz asked their name and they got it wrong ({answer}: their name): always.</summary>
    PopQuizForgotName,

    /// <summary>The hot potato opens (the whole party's game): now and then, like any other.</summary>
    HotPotatoStart,

    /// <summary>The hot potato went off in their hands: always.</summary>
    HotPotatoBlast,

    /// <summary>The hot potato went off in someone else's hands ({holder}: whose): always.</summary>
    HotPotatoSafe,

    // The fork before a boss, and the special rooms behind its doors.

    /// <summary>The doors of a fork come up, before a boss: always.</summary>
    ForkOpen,

    /// <summary>A treasure room opens (its intro): now and then, like any mini game. Won or lost: the mini games' lines.</summary>
    TreasureStart,

    /// <summary>A trap room opens (its intro): now and then, like any mini game.</summary>
    TrapStart,

    /// <summary>The trap sprang (a wrong answer, or too slow): now and then. All right (a full heal) or not: the mini games' lines.</summary>
    TrapSprung,

    /// <summary>High Stakes opens (its intro): now and then, like any mini game.</summary>
    HighStakesStart,

    /// <summary>They bet and got its brutal question right (a reward pick): always.</summary>
    HighStakesWon,

    /// <summary>They bet and got it wrong, or ran out of time (it took their HP): always.</summary>
    HighStakesLost,

    /// <summary>They passed on the bet: always.</summary>
    HighStakesPassed,

    // Waiting for the party (a regroup: Querie.ReactToWait), to the ones done, about the ones who aren't ({name}: who
    // they're waiting for, one name or several). As the wait gets going, then now and then while it lasts.

    /// <summary>Waiting for teammates to pick their rewards.</summary>
    WaitingOnPick,

    /// <summary>Waiting for teammates to finish their mini game, or the room behind a fork's door.</summary>
    WaitingOnPlay,
}

/// <summary>
/// One of Q.U.E.R.I.E.'s lines. <see cref="Audio"/>: a recorded clip of it (a path under media/audio), for when the lines
/// are voiced; null until then (the line is shown, not heard). A line with {name} can't be recorded for everyone.
/// </summary>
public sealed record QuerieLine(string Text, string? Audio = null);

/// <summary>
/// Q.U.E.R.I.E.'s lines for each moment: config/querie.json, loaded by the server at startup (QuerieContent). A line
/// may use the <see cref="Placeholders"/>, filled in when it's said. Replace or add lines there; no code changes.
/// </summary>
public sealed class QuerieLines(IReadOnlyDictionary<QuerieMoment, IReadOnlyList<QuerieLine>> lines)
{
    /// <summary>
    /// {name}: who it's said about; {monster}: the monster they're fighting; {floor}: their floor; {rival}: the rival ahead;
    /// {answer}: in the pop quiz, the right answer they missed; {holder}: in the hot potato, who it went off on.
    /// </summary>
    public static readonly IReadOnlyList<string> Placeholders = ["name", "monster", "floor", "rival", "answer", "holder"];

    /// <summary>No lines at all: Q.U.E.R.I.E. stays quiet at the stations (the tests' default).</summary>
    public static readonly QuerieLines None = new(new Dictionary<QuerieMoment, IReadOnlyList<QuerieLine>>());

    public IReadOnlyList<QuerieLine> For(QuerieMoment moment) => lines.GetValueOrDefault(moment) ?? [];

    public bool IsEmpty => lines.Values.All(l => l.Count == 0);
}
