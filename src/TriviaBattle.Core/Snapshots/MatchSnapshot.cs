using TriviaBattle.Core.Dungeon;
using TriviaBattle.Core.Matches;

namespace TriviaBattle.Core.Snapshots;

// The shapes below are exactly what screens receive (as camelCase JSON) every time a match changes.
// They are deliberately flat and display-ready so the browser code stays simple.
// All times are milliseconds since 1970-01-01 UTC on the SERVER's clock; screens correct for
// their own clock offset (see wwwroot/js/screen-connection.js) before counting down.

/// <summary>Who is looking. Decides what a snapshot is allowed to reveal (see <see cref="SnapshotBuilder"/>).</summary>
public enum ViewerRole
{
    Main,
    Player,
    Kiosk,
    Admin,
}

public sealed record Viewer(ViewerRole Role, string? StationId = null)
{
    public static readonly Viewer Main = new(ViewerRole.Main);
    public static readonly Viewer Kiosk = new(ViewerRole.Kiosk);
    public static readonly Viewer Admin = new(ViewerRole.Admin);
    public static Viewer Player(string stationId) => new(ViewerRole.Player, stationId);
}

/// <summary>The full state of one match, as one screen is allowed to see it.</summary>
/// <param name="PhaseEndsAtMs">While Playing, this is the match clock running out.</param>
/// <param name="MatchSeconds">How long the clock runs when it starts, for "60 seconds: go!" before it starts.</param>
/// <param name="EarnsTime">A Dungeon game (solo or group): every monster slain adds time to the clock.</param>
/// <param name="ContinueSeconds">Dungeon games: a continue's clock, a second paid session (0 = no continues), for "swipe for 140 more seconds".</param>
/// <param name="ContinuesUsed">Dungeon games: how many times the players have continued.</param>
/// <param name="You">Only for player screens.</param>
/// <param name="Streams">Only for admin: every player's/team's current question, with its answer.</param>
/// <param name="Format">"Classic" or "Dungeon": which game the screens draw.</param>
/// <param name="ClockStoppedLeftMs">Dungeon games, while the arcade clock is stopped (someone's in a mini game or picking a reward): the time
/// it shows. Screens show that, standing still, instead of counting down to <paramref name="PhaseEndsAtMs"/>. Null while it runs.</param>
/// <param name="ClockHeldMs">How long the clock has been held still so far this match: it pushes <paramref name="PhaseEndsAtMs"/> back, so
/// a screen showing "+10s" for time earned takes this off first.</param>
public sealed record MatchSnapshot(
    int Version,
    string MatchId,
    string Format,
    MatchPhase Phase,
    long PhaseStartedAtMs,
    long? PhaseEndsAtMs,
    string Mode,
    string ModeName,
    bool UsesTeams,
    string Category,
    string Difficulty,
    double MatchSeconds,
    bool EarnsTime,
    double ContinueSeconds,
    int ContinuesUsed,
    IReadOnlyList<PlayerView> Players,
    IReadOnlyList<TeamView> Teams,
    IReadOnlyList<Standing> Standings,
    YouView? You,
    IReadOnlyList<StreamView>? Streams,
    long? ClockStoppedLeftMs = null,
    long ClockHeldMs = 0);

/// <param name="LastAnswer">
/// Their most recent answer, for a right/wrong flash. Null if they haven't answered yet, or if
/// their answers belong to their team (2v2 Group: see <see cref="TeamView.LastAnswer"/>).
/// </param>
/// <param name="LockedOutUntilMs">Set while a wrong-answer lockout is running for whoever they answer as.</param>
/// <param name="Delve">Dungeon format: their party's delve and their own HP. Null in Classic, and in 2v2 Group (the team is one adventurer: <see cref="TeamView.Delve"/>).</param>
/// <param name="Photo">Dungeon format: their hero photo's number (0 = none). Screens fetch it from /api/photos/{matchId}/{stationId}.</param>
/// <param name="Hero">The hero they play ("tank", "wizard"...: their hero class): which 3D model and pictures the screens show.</param>
public sealed record PlayerView(
    string StationId,
    string Name,
    string? TeamId,
    int Score,
    int CorrectAnswers,
    int WrongAnswers,
    AnswerOutcomeView? LastAnswer,
    long? LockedOutUntilMs,
    DelveView? Delve,
    int Photo,
    string Hero);

/// <param name="LastAnswer">Only in 2v2 Group, where the team answers as one.</param>
/// <param name="Delve">
/// Dungeon format: the team's fight, for its lane on the main screen. In 2v2 Group the team is one
/// adventurer; otherwise its HP adds up the teammates' and each one is in <see cref="DelveView.Party"/>.
/// </param>
public sealed record TeamView(
    string Id,
    string Name,
    IReadOnlyList<string> StationIds,
    int Score,
    int CorrectAnswers,
    int WrongAnswers,
    AnswerOutcomeView? LastAnswer,
    DelveView? Delve);

/// <summary>Whether an answer was right, without saying which answer it was (safe for every screen).</summary>
/// <param name="Number">Their 1st, 2nd, 3rd... answer: changes with each answer, so screens can tell when to flash.</param>
/// <param name="TimedOut">Dungeon format: the hourglass ran out; nobody pressed.</param>
public sealed record AnswerOutcomeView(int Number, bool IsCorrect, int Points, string PressedByStationId, bool TimedOut);

/// <summary>A question on a player's screen. Never includes which answer is correct.</summary>
/// <param name="Number">Their 1st, 2nd, 3rd... question.</param>
/// <param name="Category">The question's own category (a match can mix several).</param>
/// <param name="Hidden">Dungeon format: answers a 50/50 took away (always wrong ones; the correct one is never sent).</param>
/// <param name="PeekFromMs">A Ranger's own screen: show the question from this time, before <paramref name="ShownAtMs"/> (during the
/// battle beat). Presses only count from ShownAtMs, as for everyone. Null for everyone else.</param>
/// <param name="Revealed">A Warlock's own screen, once their patron has shown it: the right answer's index. The one time a
/// question's answer is sent while it's on screen, and only to that player.</param>
/// <param name="HexedAtMs">A rival's Shuffle Hex swapped this question's answers at this time (the screen plays the swap then). Null if it hasn't.</param>
/// <param name="Cursed">A rival's Cursed Question made this one a hard one: the screen marks it.</param>
public sealed record QuestionView(
    int Number,
    int Id,
    string Category,
    string Text,
    IReadOnlyList<string> Answers,
    string? MediaUrl,
    long? ShownAtMs,
    IReadOnlyList<int>? Hidden,
    long? PeekFromMs = null,
    int? Revealed = null,
    long? HexedAtMs = null,
    bool Cursed = false);

/// <summary>
/// The answer just given for a player screen's feedback ("Correct! +100" / "Nope, it was B").
/// The question is already behind them, so the correct answer may be shown.
/// </summary>
public sealed record YourAnswerView(
    int Number,
    int ChosenIndex,
    int CorrectIndex,
    string CorrectAnswer,
    bool IsCorrect,
    int Points,
    string PressedByStationId,
    string PressedByName,
    bool TimedOut);

/// <summary>
/// Only sent to player screens: "your" view, already worked out for the current mode, so the
/// screen doesn't need to know mode rules. In 2v2 Group, the question and last answer are the
/// TEAM's (shared by both teammates); otherwise they're the player's own.
/// </summary>
/// <param name="Question">The question to answer now. Null outside Playing.</param>
/// <param name="Delve">Dungeon format: their party's delve and their own HP (the team's in 2v2 Group).</param>
/// <param name="Helping">Dungeon format, while they're downed in a party: a standing teammate's question, so they can shout the answer;
/// or a teammate's Phone a Friend call (<see cref="HelpView.Phoned"/>): that question, which their answer buttons answer.</param>
/// <param name="CallingName">Dungeon format, their Phone a Friend call is on: the teammate answering their question with them.</param>
/// <param name="Beat">Dungeon format: the battle beat after their last answer (the next question waits until it ends).</param>
/// <param name="PhotoOfferUntilMs">Photos asked for first: the intro offers one ("press the action button to put your face on your hero") until this time. Null once they've answered, or with no offer.</param>
/// <param name="PhotoAtMs">A hero photo is coming (or was taken): the station takes it at this time, after a countdown. The action button in the intro says no.</param>
/// <param name="Reward">Dungeon format, after a floor's boss: the rewards they're choosing between with their answer buttons (their question waits: <paramref name="Question"/> is null meanwhile).</param>
/// <param name="Minigame">Dungeon format, between two rooms: the mini game they're playing with their answer buttons (their question waits:
/// <paramref name="Question"/> is null meanwhile), from its intro until the moment after it ends. A special room behind a fork's door is one.</param>
/// <param name="Fork">Dungeon format, before a boss: the fork they're at, voting for a door with their answer buttons (their question
/// waits), from the boss's entrance until the room behind the door taken starts.</param>
/// <param name="Regroup">Dungeon format, in a party that went its own ways for a while (a floor's rewards, a mini game, a fork's
/// room): the party getting back together (doing their part, or waiting for the ones who still are), until it goes on together.</param>
public sealed record YouView(
    string StationId,
    string Name,
    string? TeamId,
    string? TeamName,
    int Score,
    int? TeamScore,
    QuestionView? Question,
    long? LockedOutUntilMs,
    YourAnswerView? LastAnswer,
    DelveView? Delve,
    HelpView? Helping,
    BeatView? Beat,
    long? PhotoOfferUntilMs,
    long? PhotoAtMs,
    RewardOfferView? Reward = null,
    MinigameView? Minigame = null,
    string? CallingName = null,
    QuipView? Quip = null,
    ForkView? Fork = null,
    RegroupView? Regroup = null);

/// <summary>
/// A party getting back together (Core/Dungeon/Regroup.cs) after <see cref="After"/> ("FloorRewards", "Minigame" or
/// "ForkRoom"): each does their part (plays their go, picks a reward) while the ones done wait (their question waits too),
/// then the whole party goes on together at <see cref="ArrivesAtMs"/> (null while anyone's still busy): after a floor's
/// rewards they arrive on <see cref="Floor"/> (beat "enter", the game's opening again, until their questions come up), after a
/// fork's room the boss makes its entrance, after a mini game the next monster's up. <see cref="Arrived"/> once they've gone on.
/// </summary>
/// <param name="Party">Everyone in it, in roster order.</param>
public sealed record RegroupView(int Floor, string After, IReadOnlyList<RegroupMemberView> Party, long? ArrivesAtMs, bool Arrived);

/// <summary>
/// Someone in a regroup: their answer owner id, name, station (for their face: HeroPhoto), the mini game they're still
/// playing (its kind, or null), whether they're picking a reward now (and until when: one's picked for them then), and the
/// reward they picked in it, if they have.
/// </summary>
public sealed record RegroupMemberView(string OwnerId, string Name, string StationId, string? Playing, bool Choosing, long? PickEndsAtMs, Reward? Picked);

/// <summary>
/// A fork before a boss (Core/Dungeon/Fork.cs): <see cref="Doors"/> doors that look the same, up from <see cref="OpensAtMs"/>,
/// after the boss's entrance. Votes count from <see cref="VotesFromMs"/> (A for the first door, B for the second) until
/// <see cref="EndsAtMs"/>; <see cref="Voters"/> is everyone at it, with their votes so far. Once it's decided (<see cref="Taken"/>,
/// at <see cref="TakenAtMs"/>) that door opens, and the room behind it (<see cref="Room"/>: "Treasure", "Trap" or "HighStakes",
/// sent only then: what's behind the doors is a secret) starts at <see cref="RoomFromMs"/>.
/// </summary>
/// <param name="YourVote">The door this screen's player voted for (0-based), or null.</param>
public sealed record ForkView(int Floor, int Doors, long OpensAtMs, long VotesFromMs, long EndsAtMs, IReadOnlyList<ForkVoterView> Voters,
    int? YourVote, int? Taken, long? TakenAtMs, long? RoomFromMs, string? Room);

/// <summary>Someone at a fork: their answer owner id, name, station (for their face: HeroPhoto) and the door they voted for (null: not yet).</summary>
public sealed record ForkVoterView(string OwnerId, string Name, string StationId, int? Door);

/// <summary>
/// Dungeon format: Q.U.E.R.I.E.'s latest remark on this station (Core/Dungeon/Querie.cs picks them), from
/// <paramref name="AtMs"/>: about them (<paramref name="AboutYou"/>), or a callout about a teammate the whole party
/// hears. <paramref name="Number"/> changes with each. <paramref name="Moment"/>: what kind ("Wrong", "OddOneOut"...).
/// </summary>
public sealed record QuipView(int Number, string Moment, string Text, long AtMs, bool AboutYou);

/// <summary>
/// The fight shown between two questions. The screen plays it from <see cref="StartedAtMs"/> to
/// <see cref="EndsAtMs"/>, when the next question appears. What exactly happened is in the delve's
/// LastDealt (your hit) or LastTaken (the monster's).
/// </summary>
/// <param name="Kind">"hit", "kill", "floor" (a floor cleared: its boss died), "boss" (the room before a boss's cleared: the boss steps up; with a fork first, a plain "kill", and the boss's entrance after the room: <paramref name="Entrance"/>), "hurt", "downed", "reward" (a reward just picked: what it gives), or "enter" (the opening after the intro: the hero runs into the first room, before the first question).</param>
/// <param name="ByPoison">The party's poison killed the monster (a "kill", "floor" or "boss" beat nobody answered for).</param>
/// <param name="Hit">A kill they watched rather than landed (by poison, or <paramref name="By"/>): the killing hit. Null on
/// their own beats, whose hit is <see cref="DelveView.LastDealt"/>.</param>
/// <param name="By">A teammate's answer killed it: their name (every screen in the party plays the kill together).</param>
/// <param name="Entrance">A "boss" beat that's only the boss's entrance, after the room behind a fork's door (the kill
/// before it played as a plain kill): from its curtain on. It started that far back (DungeonSettings.BossCurtainSeconds),
/// so the screens play it on the boss beat's usual timing, without the kill.</param>
public sealed record BeatView(string Kind, long StartedAtMs, long EndsAtMs, bool ByPoison = false, DealtHit? Hit = null, string? By = null,
    bool Entrance = false);

/// <summary>
/// The rewards a player is choosing between after a floor's boss (see <see cref="Reward"/>): answer button A picks
/// the first, B the second... From <see cref="PickFromMs"/>; at <see cref="EndsAtMs"/> one is picked for them.
/// </summary>
/// <param name="OpensAtMs">The cards come up (after the boss's death beat).</param>
/// <param name="Right">How many of the floor's questions they got right, of <paramref name="Answered"/>.</param>
/// <param name="ForMinigame">A mini game's prize (the screen says so) rather than the floor's.</param>
public sealed record RewardOfferView(int Floor, IReadOnlyList<RewardChoiceView> Choices, long OpensAtMs, long PickFromMs, long EndsAtMs, int Right, int Answered,
    bool ForMinigame = false);

/// <summary>One reward on offer, with the number its card shows (see DungeonRun.RewardAmount: HP, percent, seconds...).</summary>
public sealed record RewardChoiceView(Reward Reward, double Amount);

/// <summary>A reward a player picked. <see cref="Number"/> counts up, so screens can show each pick once.</summary>
/// <param name="AtMs">When it was picked (the short beat showing it starts then).</param>
/// <param name="Picked">False when time ran out and it was picked for them.</param>
/// <param name="Offer">The newest pick only: the offer it was picked from, so the moment after it can show the same cards,
/// the one picked lighting up as the others fall away (null on the others, and when it was given without an offer).</param>
/// <param name="Choice">Which of the offer's cards it was (0-based).</param>
public sealed record RewardTakenView(int Number, Reward Reward, double Amount, int Floor, long AtMs, bool Picked,
    RewardOfferView? Offer = null, int? Choice = null);

/// <summary>
/// A mini game on a player's station (see Core/Dungeon/Minigames): the intro from <see cref="IntroAtMs"/>, play from
/// <see cref="PlaysFromMs"/> to the time limit <see cref="EndsAtMs"/>, then (once <see cref="FinishedAtMs"/> is set) how it
/// went until <see cref="ResultEndsAtMs"/>. Each game's own state is in its own part (only one is set).
/// </summary>
/// <param name="Kind">Which game ("RuneLock").</param>
/// <param name="EndsAtMs">The time limit. The hot potato's is its fuse, a secret: until it goes off, this is the longest it could be.</param>
/// <param name="ResultFromMs">When the result shows: when it finished, or a moment later for a win that holds its picture first (the ring puzzle).</param>
public sealed record MinigameView(string Kind, long IntroAtMs, long PlaysFromMs, long EndsAtMs, long? FinishedAtMs, bool Won, long? ResultEndsAtMs,
    RuneLockView? RuneLock, RuneEchoView? RuneEcho = null, ChestShuffleView? ChestShuffle = null, RingPuzzleView? RingPuzzle = null,
    long? ResultFromMs = null,
    TunerView? Tuner = null,
    PopQuizView? PopQuiz = null,
    HotPotatoView? HotPotato = null,
    TreasureView? Treasure = null,
    TrapView? Trap = null,
    HighStakesView? HighStakes = null);

/// <summary>
/// The treasure room's lightning round: the question up (question <see cref="Number"/>: its <see cref="Category"/>, <see cref="Text"/>
/// and four <see cref="Answers"/>, never which is right), <see cref="Right"/> of <see cref="RightNeeded"/> so far and <see cref="Wrong"/>,
/// the buttons dead until <see cref="LockedUntilMs"/> after a wrong one. The last answer was right or not (<see cref="LastWasRight"/>,
/// at <see cref="LastAtMs"/>: the screen flashes it). Once the chest's open, what was in it: <see cref="Prize"/>, or with their
/// hands full a potion that healed <see cref="Healed"/>.
/// </summary>
public sealed record TreasureView(int RightNeeded, int Right, int Wrong, int Number, string Category, string Text, IReadOnlyList<string> Answers,
    long? LockedUntilMs, bool? LastWasRight, long? LastAtMs, PowerUp? Prize, int Healed);

/// <summary>
/// The trap room's true/false sprint: statement <see cref="Number"/> of <see cref="Statements"/> is up from <see cref="AskedAtMs"/>
/// (until then, the last one's reveal) until <see cref="AnswerByMs"/>: a question (<see cref="Category"/>, <see cref="Text"/>) with
/// one answer shown (<see cref="Shown"/>), never whether it's the right one. A says true, B false. <see cref="Right"/> and
/// <see cref="Misses"/> so far (none at all: a full heal, <see cref="Healed"/> HP); <see cref="Damage"/>: all the HP it's taken.
/// </summary>
/// <param name="Last">The last one answered, with the truth (it's been answered); null before the first.</param>
public sealed record TrapView(int Statements, int Right, int Misses, int Number, string Category, string Text, string Shown,
    long AskedAtMs, long AnswerByMs, TrapAnswerView? Last, int Damage, int Healed);

/// <summary>
/// A trap statement answered: its question, the answer shown and the right one, whether it was true, what they said
/// (<see cref="Said"/>: true or false; null, too slow), whether that was right, when, and the HP the trap took for it (0 when right).
/// </summary>
public sealed record TrapAnswerView(int Number, string Text, string Shown, string Correct, bool WasTrue, bool? Said, bool WasRight, long AtMs, int Damage);

/// <summary>
/// High Stakes: the choice until <see cref="DecideByMs"/> (A bets, D passes; <see cref="Passed"/> once they have), and what's at
/// stake (<see cref="PenaltyHp"/>: the HP a wrong answer would take). Once they've bet (<see cref="BetAtMs"/>), its brutal
/// question (<see cref="Category"/>, <see cref="Text"/>, <see cref="Answers"/>), answered from <see cref="AskedAtMs"/> to
/// <see cref="AnswerByMs"/>; once it's been answered, the button pressed (<see cref="Chosen"/>: null, too slow, at
/// <see cref="AnsweredAtMs"/>), the right one (<see cref="Correct"/>), and the HP a wrong one cost (<see cref="Penalty"/>).
/// </summary>
public sealed record HighStakesView(long DecideByMs, int PenaltyHp, bool Passed, long? BetAtMs, long? AskedAtMs, long? AnswerByMs,
    string? Category, string? Text, IReadOnlyList<string>? Answers, int? Chosen, int? Correct, long? AnsweredAtMs, int Penalty);

/// <summary>
/// The hot potato: the party round the table (<see cref="Seats"/>, in the order the bomb goes round; <see cref="You"/> is
/// this screen's), who's holding it (<see cref="Holder"/>, since <see cref="CaughtAtMs"/>; their presses count from
/// <see cref="ThrowFromMs"/>), and the runes they press to throw it (<see cref="Sequence"/>, 0-3 = A-D, <see cref="Entered"/>
/// of them so far). The fuse was lit at PlaysFromMs and goes off somewhere between <see cref="FuseShortestMs"/> and
/// <see cref="FuseLongestMs"/> after it: when isn't sent until it has (<see cref="BlastOwnerId"/>, <see cref="BlastDamage"/>).
/// </summary>
/// <param name="Passes">Throws so far, and <paramref name="Fumbles"/> wrong runes: each changes once per throw or fumble, so screens can show each once.</param>
/// <param name="FumbledUntilMs">After a fumble the holder's buttons are dead until then.</param>
public sealed record HotPotatoView(IReadOnlyList<HotPotatoSeatView> Seats, int You, int Holder, long CaughtAtMs, long ThrowFromMs,
    IReadOnlyList<int> Sequence, int Entered, int Passes, int Fumbles, long? FumbledUntilMs, long FuseShortestMs, long FuseLongestMs,
    string? BlastOwnerId = null, int BlastDamage = 0);

/// <summary>One player at the hot potato: their answer owner id, name, and station (for their face: HeroPhoto).</summary>
public sealed record HotPotatoSeatView(string OwnerId, string Name, string StationId);

/// <summary>
/// The pop quiz: questions about their own run. The one up is <see cref="Topic"/> with its four <see cref="Answers"/>
/// (never which is right), from <see cref="AskedAtMs"/> (until then, the last answer's reveal); it's question
/// <see cref="Number"/>. <see cref="RightNeeded"/> right wins, <see cref="Strikes"/> wrong loses. Once it's over, the one
/// up is the last one answered.
/// </summary>
/// <param name="Last">The last answer, with which was right (it's been answered); null before the first.</param>
public sealed record PopQuizView(int RightNeeded, int Strikes, int Right, int Wrong, int Number, Dungeon.Minigames.PopQuizTopic Topic,
    IReadOnlyList<string> Answers, long AskedAtMs, PopQuizAnswerView? Last);

/// <summary>A pop quiz answer: the question (its topic and answers), the button pressed, and the right one.</summary>
public sealed record PopQuizAnswerView(int Number, Dungeon.Minigames.PopQuizTopic Topic, IReadOnlyList<string> Answers, int Chosen, int Correct, bool WasRight, long AtMs);

/// <summary>
/// The tuner: four bars (A-D). Bar i was at <see cref="TunerBarView.Level"/> (0-1) at <see cref="TunerBarView.AtMs"/> and
/// sinks <see cref="TunerBarView.Rate"/> a second until it's empty; its target zone is <see cref="TunerBarView.ZoneLow"/> to
/// <see cref="TunerBarView.ZoneHigh"/>. All four held in their zones together for <see cref="HoldMs"/> wins it.
/// </summary>
public sealed record TunerView(IReadOnlyList<TunerBarView> Bars, long HoldMs, int Presses);

/// <param name="InSinceMs">Tapped while in its zone and still in it: since when it's been in (the hold counts from then).</param>
public sealed record TunerBarView(double Level, long AtMs, double Rate, double ZoneLow, double ZoneHigh, long? InSinceMs = null);

/// <summary>
/// The ring puzzle. This round's picture is cut into <see cref="Rings"/> rings (0 = the middle disc), ring i turned
/// <see cref="Offsets"/>[i] steps clockwise out of line (<see cref="Steps"/> to a full turn); A and D turn ring
/// <see cref="Selected"/>. Presses count from <see cref="RoundStartsAtMs"/>; until then, after a solved round, the screen
/// shows that round's picture (<see cref="SolvedRings"/>: how many rings it had): its last ring turning into place, then
/// whole from <see cref="WholeAtMs"/> (also when the last round's picture is, for the win).
/// </summary>
public sealed record RingPuzzleView(int Round, int Rounds, int Rings, int Steps, IReadOnlyList<int> Offsets, int Selected,
    long RoundStartsAtMs, int? SolvedRings, int Presses, long? WholeAtMs = null);

/// <summary>
/// The rune echo (a "Simon says"). This round's runes (<see cref="Sequence"/>, 0-3 = A-D) light one every <see cref="StepMs"/> from
/// <see cref="ShowFromMs"/>, each for <see cref="LitMs"/>; presses count from <see cref="InputFromMs"/>. The sequence goes to the player's
/// own screen only (it's what they're shown).
/// </summary>
/// <param name="Entered">How many of this round's runes they've pressed back right.</param>
/// <param name="Presses">Presses that counted (changes with each); <paramref name="LastRune"/> and <paramref name="LastWasRight"/> say how the last went.</param>
public sealed record RuneEchoView(int Round, int Rounds, IReadOnlyList<int> Sequence, long ShowFromMs, long StepMs, long LitMs, long InputFromMs,
    int Entered, int Presses, int LastRune, bool LastWasRight);

/// <summary>
/// The chest shuffle (a shell game). From <see cref="RoundStartsAtMs"/> the coin shows in chest <see cref="CoinChest"/> for
/// <see cref="RevealMs"/>, then each swap (the two places in <see cref="Swaps"/>) takes <see cref="SwapMs"/>; picks count from
/// <see cref="PickFromMs"/>. Chests and places are numbered 0-4, left to right (place 4 is the action button).
/// </summary>
/// <param name="FinalPlaces">Which chest is in each place once they stop (for showing where the coin was).</param>
/// <param name="FoundAt">After a right pick: the place it was in, shown until the next round starts.</param>
/// <param name="LastPickAtMs">When they last picked: the coin pops out of a right pick's chest from then.</param>
public sealed record ChestShuffleView(int Round, int Rounds, int CoinChest, long RoundStartsAtMs, long RevealMs, long SwapMs,
    IReadOnlyList<int[]> Swaps, long PickFromMs, IReadOnlyList<int> FinalPlaces, int Picks, int? LastPick, bool LastWasRight, int? FoundAt,
    long? LastPickAtMs = null);

/// <summary>
/// The rune lock. The needle turns at <see cref="DegreesPerSecond"/> (negative: anticlockwise) from <see cref="TurnAngle"/>
/// at <see cref="TurnStartedAtMs"/>: the screen spins it from those, and the server works out hits from the same numbers.
/// Angles are degrees clockwise from the top.
/// </summary>
/// <param name="MarkAngle">The middle of the glowing mark, <paramref name="MarkDegrees"/> wide.</param>
/// <param name="LockedUntilMs">After a miss: the buttons are dead until then.</param>
/// <param name="Presses">Presses that counted so far (it changes with each, so screens can flash it once); <paramref name="LastWasHit"/> says how the last went.</param>
public sealed record RuneLockView(int Hits, int HitsNeeded, long? LockedUntilMs, long TurnStartedAtMs, double TurnAngle, double DegreesPerSecond,
    double MarkAngle, double MarkDegrees, int Presses, bool LastWasHit);

/// <summary>
/// A teammate's question shown to a downed player, or to the teammate they phoned (Phoned: their buttons answer it;
/// the caller's hourglass, AttackStartedAtMs to AttackAtMs, is the one running). Never includes which answer is correct.
/// </summary>
public sealed record HelpView(string Name, QuestionView Question, bool Phoned = false, long? AttackStartedAtMs = null, long? AttackAtMs = null);

/// <summary>
/// Dungeon format: one adventurer's fight. The floor, monster, kills, path and <see cref="LastHit"/> are
/// their party's (teammates share them); HP, streak, hourglass, downed and the other hits are their own.
/// </summary>
/// <param name="Floor">1-based, counting from the top of the dungeon.</param>
/// <param name="Room">Which monster of the floor this is (1-based), of <paramref name="RoomsOnFloor"/>.</param>
/// <param name="AttackAtMs">The monster's hourglass runs out at this time. Null while it's stopped (buttons dead).</param>
/// <param name="DownedUntilMs">Set while they're downed.</param>
/// <param name="LastHit">The last hit on the monster by anyone in the party; its Number changes with each hit, so screens can animate it once.</param>
/// <param name="LastDealt">The last hit they landed themselves (for "you hit it for 30").</param>
/// <param name="LastTaken">The last hit they took; numbered like LastHit.</param>
/// <param name="Path">Every monster of the Depth they're in, to its boss, in order. Ones before (Floor, Room) are beaten.</param>
/// <param name="ReviveProgress">While they're downed in a party: teammates' right answers so far, of <paramref name="ReviveNeeded"/>.</param>
/// <param name="Party">Everyone in their party, them included (just them in a party of one).</param>
/// <param name="PowerUp">The power-up they're holding, for the action button (null if none).</param>
/// <param name="FireballReady">Their next right answer is a fireball.</param>
/// <param name="Shielded">The next hit they take does no damage.</param>
/// <param name="FrozenUntilMs">Their hourglass is frozen until then.</param>
/// <param name="LastPowerUp">The last power-up they used; its Number changes with each use.</param>
/// <param name="Foes">Every monster still alive in the room, the one being fought (<paramref name="Monster"/>) first.</param>
/// <param name="HeroClass">The hero class they fight as ("tank", "healer"...: the hero keys).</param>
/// <param name="BossCharge">Fighting a boss: its charge for their question now, 0-based, of <paramref name="BossChargeSteps"/>
/// (the last step is full charge: a miss takes its big blow, a right answer staggers it).</param>
/// <param name="BossChargeSteps">How many steps the boss's charge cycle has; 0 when they aren't fighting a boss.</param>
/// <param name="Trial">Their answers on this floor so far: its reward needs <paramref name="RewardAccuracy"/> of them right.</param>
/// <param name="LastTrial">How they did on the last floor cleared, and whether it earned a reward (null before the first).</param>
/// <param name="RewardAccuracy">The share of a floor's questions to get right for its reward (0 with rewards off).</param>
/// <param name="Rewards">Every reward they've picked, in order (Number counts up, so screens can show each pick once).</param>
/// <param name="LastStands">Last Stand rewards still to come.</param>
/// <param name="Minigame">The mini game they're playing now ("RuneLock"...; "Fork" while they're at one, choosing a door), null when they
/// aren't (the main screen shows they're in one).</param>
/// <param name="MinigamesWon">Mini games they've won so far.</param>
/// <param name="Lives">Lives left, of <paramref name="MaxLives"/> (0 there: no limit). Each downing costs one.</param>
/// <param name="Out">Downed on their last life: out until a continue (they don't get up; <paramref name="DownedUntilMs"/> is null).</param>
/// <param name="CountdownFromMs">The hourglass's last seconds start here (<paramref name="AttackAtMs"/> minus DungeonSettings.HourglassCountdownSeconds):
/// the station winds up for the attack from then. Null while it's stopped, or with the countdown off.</param>
/// <param name="FogFromMs">A rival's Fog Bomb: their answers are blurred from then until <paramref name="FogUntilMs"/>.</param>
/// <param name="LastSabotage">The last rival's Fog Bomb or Tiny Hourglass that came at them (null before the first).</param>
/// <param name="Mirrored">A Mirror Shield is up: the next hit they take bounces back.</param>
/// <param name="DiceReady">Lucky Dice are ready: their next right answer rolls them.</param>
/// <param name="BossEntranceAtMs">After the room behind a fork's door, when the boss's entrance began (the main screen announces the
/// boss then, not at the kill before the doors); null when there's been none.</param>
/// <param name="ClockEndsAtMs">A race or a team battle (a clock per side): when their side's time runs out (null with one clock for the match);
/// <paramref name="ClockStoppedLeftMs"/> while it's held still. <paramref name="TimeUp"/>: their side's done, waiting for the others.</param>
public sealed record DelveView(
    int Floor,
    int Room,
    int RoomsOnFloor,
    string DepthId,
    string DepthName,
    MonsterView Monster,
    int Hp,
    int MaxHp,
    int Streak,
    int Kills,
    long? AttackStartedAtMs,
    long? AttackAtMs,
    long? DownedUntilMs,
    DealtHit? LastHit,
    DealtHit? LastDealt,
    TakenHit? LastTaken,
    IReadOnlyList<PathStepView> Path,
    int ReviveProgress,
    int ReviveNeeded,
    IReadOnlyList<PartyMemberView> Party,
    PowerUp? PowerUp,
    bool FireballReady,
    bool Shielded,
    long? FrozenUntilMs,
    PowerUpUse? LastPowerUp,
    IReadOnlyList<MonsterView> Foes,
    string HeroClass,
    int BossCharge = 0,
    int BossChargeSteps = 0,
    FloorTrial? Trial = null,
    FloorTrial? LastTrial = null,
    double RewardAccuracy = 0,
    IReadOnlyList<RewardTakenView>? Rewards = null,
    int LastStands = 0,
    string? Minigame = null,
    int MinigamesWon = 0,
    int Lives = 0,
    int MaxLives = 0,
    bool Out = false,
    long? CountdownFromMs = null,
    long? FogFromMs = null,
    long? FogUntilMs = null,
    SabotageView? LastSabotage = null,
    long? ClockEndsAtMs = null,
    long? ClockStoppedLeftMs = null,
    bool TimeUp = false,
    bool Mirrored = false,
    bool DiceReady = false,
    long? BossEntranceAtMs = null);

/// <summary>
/// A rival's Fog Bomb or Tiny Hourglass that came at them (Number counts up: the screen shows each once), from FromName; Blocked: their
/// Shield soaked it; Reflected: their Mirror Shield sent it back at FromName; Bounced: it was their own, and FromName's Mirror Shield sent it back.
/// </summary>
public sealed record SabotageView(int Number, PowerUp PowerUp, string FromName, bool Blocked, long AtMs, bool Reflected = false, bool Bounced = false);

/// <summary>One member of a party: a player, or a team in 2v2 Group.</summary>
/// <param name="ReviveProgress">While downed: teammates' right answers so far towards reviving them.</param>
/// <param name="Lives">Lives left (0 with no limit).</param>
/// <param name="Out">Out of lives: they sit out (no reviving them) until a continue.</param>
public sealed record PartyMemberView(string OwnerId, string Name, int Hp, int MaxHp, long? DownedUntilMs, int ReviveProgress, int Lives = 0, bool Out = false);

/// <summary>One monster on the path through a Depth. A pack's monsters share a Room; Slot is each one's place in it (1 = in front).</summary>
public sealed record PathStepView(int Floor, int Room, string Name, string Sprite, bool IsBoss, int Slot = 1);

/// <param name="Sprite">A built-in placeholder sprite key, or a picture path once real art exists.</param>
/// <param name="PoisonStacks">A Healer's poison on it: each stack hurts it every tick.</param>
/// <param name="Affix">Its twist ("Speedy", "Armored", "Vampiric": see Core/Dungeon/Affix.cs), deeper down; null for most.</param>
public sealed record MonsterView(string Name, string Sprite, int Hp, int MaxHp, bool IsBoss, int PoisonStacks = 0, Affix? Affix = null);

/// <summary>Admin only: where one player/team is up to.</summary>
public sealed record StreamView(string OwnerId, int Number, string QuestionText, string CorrectAnswer, int Answered, int Correct);
