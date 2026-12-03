using TriviaBattle.Core.Dungeon;
using TriviaBattle.Core.Dungeon.Minigames;
using TriviaBattle.Core.Input;
using TriviaBattle.Core.Modes;
using TriviaBattle.Core.Questions;

namespace TriviaBattle.Core.Matches;

/// <summary>
/// Runs one match: moves through the phases, accepts button presses, and scores answers.
/// This is the single source of truth for a match. Screens only display what it says.
///
/// Every match is a timed rapid-fire round. While the clock runs (Playing), each answer owner
/// (a player, or a team in 2v2 Group) has their own <see cref="QuestionStream"/>: a press answers
/// their current question and the next one appears straight away. Wrong answers cost a lockout
/// or points, depending on <see cref="MatchSettings.WrongAnswerPenalty"/>.
///
/// How it's driven:
/// <list type="bullet">
///   <item><see cref="Tick"/> is called several times a second; it ends lockouts and phases when their time is up.</item>
///   <item><see cref="HandlePress"/> is called for each button press at one of this match's stations.</item>
/// </list>
/// Both return the <see cref="MatchEvent"/>s that happened (empty if nothing changed).
///
/// In <see cref="GameFormat.Dungeon"/> the match also has a <see cref="DungeonRun"/>, which this class
/// tells about every answer and tick: correct answers hit the party's monster, wrong ones (or its
/// hourglass running out) get the answer owner hit back. The combat rules are all in there.
///
/// The current time is always passed in rather than read from a clock, which keeps the
/// engine predictable and easy to test.
///
/// NOT thread-safe on purpose: the server's MatchHost makes sure only one call runs at a time.
/// </summary>
public sealed class MatchEngine
{
    private static readonly IReadOnlyList<MatchEvent> NothingHappened = [];

    private readonly Dictionary<string, QuestionStream> _streams;
    private readonly DungeonRun? _dungeon;

    /// <summary>The time of the last Tick, so a tick can tell which questions appeared since (<see cref="QuestionShown"/>).</summary>
    private DateTimeOffset _lastTickAt;

    /// <param name="questions">The question pool. Every answer owner gets their own order of it.</param>
    /// <param name="random">Shuffles each owner's question order. Tests pass a seeded one.</param>
    /// <param name="dungeon">The floors and monsters. Required when <see cref="MatchSettings.Format"/> is Dungeon.</param>
    /// <param name="querie">Dungeon format: Q.U.E.R.I.E.'s lines for the stations (config/querie.json); none, and he's quiet there.</param>
    public MatchEngine(
        string matchId,
        MatchSetup setup,
        IReadOnlyList<Question> questions,
        IGameMode mode,
        MatchSettings settings,
        DateTimeOffset now,
        Random random,
        DungeonMap? dungeon = null,
        QuerieLines? querie = null,
        HighStakesQuestions? highStakes = null)
    {
        if (questions.Count == 0)
            throw new ArgumentException("A match needs at least one question.", nameof(questions));

        MatchId = matchId;
        Setup = setup;
        Mode = mode;
        Settings = settings;
        // A photo from the lobby only counts in a game with photos (not Classic, not with them switched off).
        Roster = new MatchRoster(setup, takesPhotos: settings.Format == GameFormat.Dungeon && settings.Dungeon.HeroPhotos);
        StartedAt = now;
        CategoryName = string.Join(", ", questions.Select(q => q.Category).Distinct().Order());

        // The chosen difficulty comes first; other difficulties only fill in for the very fast.
        _streams = Roster.Players
            .Select(Mode.GetAnswerOwnerId)
            .Distinct()
            .ToDictionary(ownerId => ownerId, ownerId => new QuestionStream(ownerId, questions
                .OrderBy(q => q.Difficulty == setup.Difficulty ? 0 : 1)
                .ThenBy(_ => random.Next())
                .ToList()));

        if (settings.Format == GameFormat.Dungeon)
        {
            if (dungeon == null)
                throw new ArgumentException("Dungeon format needs the dungeon map.", nameof(dungeon));
            // High Stakes' bank: its questions in this match's categories, if it has any (HighStakesQuestions.For).
            var brutal = highStakes?.For(questions.Select(q => q.Category).Distinct());
            _dungeon = new DungeonRun(Roster, Mode, _streams, dungeon, settings.Dungeon, random, querie, brutal);
        }

        EarnsTime = _dungeon != null;
        RoundSeconds = EarnsTime
            ? settings.Dungeon.ClockStartSeconds
            : settings.MatchSeconds;

        EnterPhase(MatchPhase.Intro, now, settings.IntroSeconds);
        _lastTickAt = now;

        // Hero photos on by default: everyone's station takes one after a moment and the countdown, unless they
        // say no. Not for players whose photo was settled in the lobby (they brought one, or chose none).
        if (OffersPhotos && settings.Dungeon.PhotoByDefault)
            foreach (var player in Roster.Players.Where(p => !p.PhotoFromLobby))
                player.SchedulePhoto(now + PhotoLead + TimeSpan.FromSeconds(settings.Dungeon.PhotoCountdownSeconds), cameraOn: false);
    }

    public string MatchId { get; }
    public MatchSetup Setup { get; }
    public IGameMode Mode { get; }
    public MatchSettings Settings { get; }
    public MatchRoster Roster { get; }
    public DateTimeOffset StartedAt { get; }

    /// <summary>The category name(s), taken from the questions (the setup only has ids): "Movies, Music".</summary>
    public string CategoryName { get; }

    /// <summary>
    /// A Dungeon game (solo or group): the clock is an arcade clock. A paid session starts at
    /// <see cref="DungeonSettings.ClockStartSeconds"/> and every kill adds time (see
    /// <see cref="DungeonRun.SecondsEarnedBy"/>), with no cap: it lasts until it runs out. Then a swipe continues
    /// (a new paid session). Classic plays a fixed round of <see cref="MatchSettings.MatchSeconds"/>.
    /// </summary>
    public bool EarnsTime { get; }

    /// <summary>How long the clock runs when Playing starts (a Dungeon game's grows from there).</summary>
    public double RoundSeconds { get; }

    /// <summary>Dungeon games: how many times the players continued (a swipe: another paid session).</summary>
    public int ContinuesUsed { get; private set; }

    public MatchPhase Phase { get; private set; }
    public DateTimeOffset PhaseStartedAt { get; private set; }

    /// <summary>
    /// When the current phase is scheduled to end. Screens use this for countdowns (the match clock while Playing).
    /// With a clock per side (<see cref="PartyClocks"/>) it's the last side's end: Playing goes on until every side's done.
    /// </summary>
    public DateTimeOffset PhaseEndsAt { get; private set; }

    private readonly Dictionary<string, PartyClock> _partyClocks = new();

    /// <summary>
    /// A Dungeon game with several sides (a race: each player; a team battle: each team) runs a clock per side, from
    /// when Playing starts: each plays on its own time and is done when it runs out, with no continue. Empty with one
    /// side (solo, a party), which plays on the match's clock and can continue.
    /// </summary>
    public IReadOnlyCollection<PartyClock> PartyClocks => _partyClocks.Values;

    /// <summary>The clock of an answer owner's side, or null when the match has one clock.</summary>
    public PartyClock? ClockOf(string ownerId) =>
        _dungeon?.FindAdventurer(ownerId) is { } adventurer ? _partyClocks.GetValueOrDefault(adventurer.PartyId) : null;

    /// <summary>Goes up by one every time anything changes. Screens use it to ignore stale updates.</summary>
    public int Version { get; private set; }

    public bool WasAborted { get; private set; }

    public bool IsFinished => Phase == MatchPhase.Finished;

    /// <summary>Every answer owner's question stream, in roster order.</summary>
    public IReadOnlyCollection<QuestionStream> Streams => _streams.Values;

    /// <summary>The stream a player answers in: their own, or their team's in 2v2 Group.</summary>
    public QuestionStream StreamFor(Player player) => _streams[Mode.GetAnswerOwnerId(player)];

    public QuestionStream? FindStream(string ownerId) => _streams.GetValueOrDefault(ownerId);

    public bool IsDungeon => Settings.Format == GameFormat.Dungeon;

    /// <summary>Dungeon format: the parties' delves and the adventurers. Null in Classic format.</summary>
    public DungeonRun? Dungeon => _dungeon;

    public bool HasStation(string stationId) => Roster.FindPlayer(stationId) != null;

    public IReadOnlyList<Standing> GetStandings() => Standings.Calculate(Roster, Mode.UsesTeams);

    // ------------------------------------------------------------------
    // Inputs
    // ------------------------------------------------------------------

    /// <summary>
    /// Ends any lockouts that have run out, lets monsters whose hourglass ran out attack (Dungeon
    /// format), and moves to the next phase when the current one's time is up.
    /// </summary>
    public IReadOnlyList<MatchEvent> Tick(DateTimeOffset now)
    {
        if (IsFinished)
            return NothingHappened;

        var events = new List<MatchEvent>();

        foreach (var stream in _streams.Values.Where(s => s.LockedOutUntil != null && now >= s.LockedOutUntil))
        {
            stream.EndLockout();
            Version++;
            events.Add(new LockoutEnded(stream.OwnerId));

            if (_dungeon != null && Phase == MatchPhase.Playing && _dungeon.ButtonsWorkAgain(stream.OwnerId, now))
                events.Add(new AdventurerGotUp(stream.OwnerId));
        }

        events.AddRange(HoldTheClock(now));

        if (_dungeon != null && Phase == MatchPhase.Playing && now < PhaseEndsAt)
        {
            // A battle beat ran out since the last tick: that owner's next question is up.
            foreach (var stream in _streams.Values.Where(s => s.CurrentShownAt > _lastTickAt && s.CurrentShownAt <= now))
                events.Add(new QuestionShown(stream.OwnerId));

            // A rival's Shuffle Hex: their answers swap places once their question has been up a moment.
            foreach (var hexed in _dungeon.HexesDue(now))
            {
                Version++;
                events.Add(new QuestionHexed(hexed.OwnerId));
            }

            // A Warlock's patron shows the answer as the hourglass runs low (before the monster can attack).
            foreach (var warlock in _dungeon.RevealsDue(now))
            {
                Version++;
                events.Add(new PatronRevealed(warlock.OwnerId));
            }

            // Phone a Friend calls one of them can't go on with (downed, off to a mini game) end: the friend's question goes on.
            _dungeon.EndStaleCalls(now);

            // The hourglass's last seconds: the room counts each one down (no state changes: nothing to redraw).
            foreach (var (adventurer, secondsLeft) in _dungeon.HourglassCountdowns(now))
                events.Add(new HourglassCountdown(adventurer.OwnerId, secondsLeft));

            foreach (var adventurer in _dungeon.AttacksDue(now))
                events.AddRange(MonsterAttacks(adventurer.OwnerId, now));

            // A Healer's poison: damage every tick, and a kill like any other (it earns time on the clock).
            foreach (var (partyId, damage, kill) in _dungeon.TickPoison(now))
            {
                Version++;
                events.Add(new MonsterPoisoned(partyId, damage, kill));
                if (kill != null)
                {
                    AddTime(partyId, _dungeon.SecondsEarnedBy(partyId, kill), now);
                    _dungeon.PartyKilled(partyId, kill, killerId: null, now); // a kill beat for the party, as for any kill
                    events.AddRange(StartMinigames(partyId, kill, now));
                    events.AddRange(OpenFork(partyId, kill, now));
                }
                if (kill?.FloorCleared == true)
                    events.AddRange(OfferRewards(partyId, now));
            }

            // Too long choosing a reward: one is picked for them.
            foreach (var chooser in _dungeon.RewardsDue(now))
                events.AddRange(ChooseReward(chooser.OwnerId, choice: null, now));

            // Forks before a boss: decided when time's up to vote; once the door taken has opened, the room behind it starts.
            _dungeon.ForksDue(now, out var decided, out var entered);
            foreach (var fork in decided)
            {
                Version++;
                events.Add(new ForkDecided(fork.PartyId, fork.Taken!.Value, fork.Room!.Value));
            }
            foreach (var player in entered)
            {
                Version++;
                events.Add(new MinigameStarted(player.OwnerId, player.Minigame!.Kind));
                events.AddRange(QuerieOnMinigame(player.OwnerId, MinigameBeat.Start, now));
            }

            // A special room's own clocks (a trap's statement, High Stakes' choice or question) running out: as if pressed.
            foreach (var (adventurer, result) in _dungeon.MinigameClocksDue(now))
            {
                Version++;
                events.AddRange(MinigamePressEvents(adventurer.OwnerId, result, now));
            }

            // Mini games: lost when their time runs out; over once their result has been shown.
            _dungeon.MinigamesDue(now, out var wonNow, out var lost, out var over, out var bossEntrances);
            foreach (var winner in wonNow)
            {
                events.Add(new MinigamePlayed(winner.OwnerId, MinigamePress.Won)); // won by how things stand (the tuner), heard like a winning press
                events.AddRange(QuerieOnMinigame(winner.OwnerId, MinigameBeat.Won, winner.Minigame?.FinishedAt ?? now));
            }
            foreach (var loser in lost)
            {
                events.Add(new MinigameLost(loser.OwnerId));
                events.AddRange(QuerieOnMinigame(loser.OwnerId, MinigameBeat.Lost, loser.Minigame?.FinishedAt ?? now));
            }
            foreach (var done in over)
            {
                Version++;
                events.Add(new MinigameOver(done.OwnerId));
                if (done.Offer is { } offer)
                    events.Add(new RewardOffered(done.OwnerId, offer)); // won: a reward to pick
            }
            foreach (var bossNext in bossEntrances)
                events.Add(new BossEntered(bossNext.OwnerId)); // after a fork's room: the boss's entrance, then its question
            if (lost.Count > 0 || wonNow.Count > 0)
                Version++;

            // Parties that waited for each other (a floor's rewards, a mini game, a fork's room) go on together, every screen
            // at once: on to the next floor, the boss's entrance, or the next monster; then they're all back in the fight.
            // After the mini games above, so the last one ending sends them on in the same tick.
            if (_dungeon.RegroupsDue(now, out var regrouped, out var regroupEntrances))
                Version++;
            foreach (var regroup in regrouped)
                events.Add(new PartyArrived(regroup.PartyId, regroup.Floor, regroup.After));
            foreach (var bossNext in regroupEntrances)
                events.Add(new BossEntered(bossNext.OwnerId)); // after a fork's room: the boss's entrance, then its question

            // Q.U.E.R.I.E. to whoever's still waiting for their party, about who they're waiting for.
            var waitRemarks = _dungeon.CommentateWaits(now);
            foreach (var quip in waitRemarks)
                events.Add(new QuerieSpoke(quip));
            if (waitRemarks.Count > 0)
                Version++;
        }

        // Hero photos: each second of the station's countdown, and the moment it's taken (0), where the camera is on.
        foreach (var player in Roster.Players.Where(p => p.PhotoAt != null && p.PhotoCameraOn && p.Photo == 0))
        {
            for (var left = (int)Settings.Dungeon.PhotoCountdownSeconds; left >= 0; left--)
            {
                var moment = player.PhotoAt!.Value - TimeSpan.FromSeconds(left);
                if (moment > _lastTickAt && moment <= now)
                    events.Add(new PhotoCountdown(player.StationId, left));
            }
        }
        _lastTickAt = now;

        // A clock per side (a race, a team battle): each side is done when its own time runs out or it's all out of lives,
        // and Playing ends when the last one is.
        if (_partyClocks.Count > 0 && Phase == MatchPhase.Playing)
        {
            events.AddRange(FinishSides(now));
            if (_partyClocks.Values.All(c => c.IsDone))
                events.AddRange(AdvanceToNextPhase(now));
            else
                PhaseEndsAt = LastSideEndsAt(now);
            return events;
        }

        // The clock running out ends Playing, and so does everyone being out of lives (DungeonSettings.Lives).
        var everyoneOut = Phase == MatchPhase.Playing && _dungeon?.EveryoneOut == true;
        if (now >= PhaseEndsAt || everyoneOut)
            events.AddRange(AdvanceToNextPhase(now));

        return events;
    }

    /// <summary>
    /// Handles a button press: answers that owner's current question, or (the action button, Dungeon
    /// format) uses their power-up. In the intro, the action button is for the hero photo (see
    /// <see cref="PhotoButton"/>). Other presses outside Playing are ignored.
    /// </summary>
    public IReadOnlyList<MatchEvent> HandlePress(ButtonPress press, DateTimeOffset now)
    {
        var player = Roster.FindPlayer(press.StationId);
        if (Phase == MatchPhase.Intro && player != null && press.IsAction)
            return PhotoButton(player, now);
        if (Phase != MatchPhase.Playing || player == null || press.PressedAt > PhaseEndsAt)
            return NothingHappened;

        var stream = StreamFor(player);
        // Their side's time is up (a race, a team battle): they wait for the others. Pressed after it ran out counts as up,
        // though the tick that finishes the side hasn't come yet.
        if (ClockOf(stream.OwnerId) is { } side && (side.IsDone || press.PressedAt > side.EndsAt))
            return NothingHappened;
        // Dungeon format: what the buttons do depends on where they are (null in Classic).
        var adventurer = _dungeon?.FindAdventurer(stream.OwnerId);
        if (adventurer is { Fork: not null })
            return VoteDoor(stream.OwnerId, press); // at a fork before a boss: the answer buttons vote for a door
        if (adventurer is { Minigame: not null })
            return PlayMinigame(stream.OwnerId, press); // between two rooms: the buttons play the mini game (the action button too)
        if (adventurer is { IsWaitingForParty: true })
            return NothingHappened; // waiting for teammates to finish (a mini game, a reward to pick): the party goes on together
        // After a boss: the answer buttons pick a reward. The action button picks nothing: their power-up waits for the fight.
        if (adventurer is { IsChoosing: true })
            return ChooseReward(stream.OwnerId, press.AnswerIndex, now);
        if (press.IsAction)
            return UsePowerUp(stream.OwnerId, now);

        // Phone a Friend: a teammate's question is up on their screen (theirs waits), and their answer buttons answer
        // it for them: it's the teammate's answer, scored as theirs (the hit is the caller's).
        if (_dungeon?.CallerFor(stream.OwnerId) is { } callerId)
        {
            stream = _streams[callerId];
            player = Roster.Players.First(p => Mode.GetAnswerOwnerId(p) == callerId);
        }

        var shownAt = stream.CurrentShownAt!.Value;

        if (stream.IsLockedOutAt(press.PressedAt))
            return NothingHappened;
        if (press.PressedAt < shownAt + TimeSpan.FromSeconds(Settings.NewQuestionGraceSeconds))
            return NothingHappened; // pressed before the new question could have been read
        if (_dungeon?.IsHidden(stream.OwnerId, stream.CurrentNumber, press.AnswerIndex) == true)
            return NothingHappened; // a 50/50 took that answer away

        var question = stream.CurrentQuestion;
        var isCorrect = press.AnswerIndex == question.CorrectIndex;
        var losesPoints = !isCorrect && Settings.WrongAnswerPenalty == WrongAnswerPenalty.LosePoints;

        // Dungeon format: a correct answer is an attack, and its points are what it did: all the damage
        // (a Wizard's splash included) plus any HP a Healer's answer healed.
        var dealt = isCorrect ? _dungeon?.Strike(stream.OwnerId, press.PressedAt - shownAt, now) : null;
        var correctPoints = dealt != null ? dealt.TotalDamage + dealt.Healed : Settings.CorrectPoints;

        var answer = new GivenAnswer(
            stream.OwnerId,
            stream.CurrentNumber,
            question,
            press.StationId,
            press.AnswerIndex,
            isCorrect,
            Points: isCorrect ? correctPoints : losesPoints ? -Settings.WrongAnswerPoints : 0,
            press.PressedAt,
            ResponseTime: press.PressedAt - shownAt);

        // Dungeon format: the next question waits while the screen shows the fight (a battle beat).
        stream.Record(answer, now + TimeSpan.FromSeconds(_dungeon?.BeatSecondsAfter(dealt) ?? 0), _dungeon?.DifficultyAfterAnswer(stream.OwnerId));
        Mode.ScoreAnswer(answer, player, Roster);

        if (!isCorrect && Settings.WrongAnswerPenalty == WrongAnswerPenalty.Lockout)
            stream.LockOut(now + TimeSpan.FromSeconds(Settings.LockoutSeconds));

        Version++;
        List<MatchEvent> events = [new AnswerGiven(answer)];
        if (_dungeon == null)
            return events;

        if (dealt != null)
        {
            events.Add(new MonsterHit(stream.OwnerId, dealt));
            if (dealt.Found is { } found)
                events.Add(new PowerUpFound(stream.OwnerId, found));
            if (dealt.RevivedOwnerId is { } revived)
                events.Add(new AdventurerGotUp(revived)); // their teammates' right answers brought them back
            var partyId = _dungeon.FindAdventurer(stream.OwnerId)!.PartyId;
            AddTime(partyId, _dungeon.SecondsEarnedBy(partyId, dealt), now);
            if (dealt.Killed)
                _dungeon.PartyKilled(partyId, dealt, stream.OwnerId, now); // the teammates watch it: the same kill beat, together
            if (dealt.FloorCleared)
                events.AddRange(OfferRewards(partyId, now));
            events.AddRange(StartMinigames(partyId, dealt, now));
            events.AddRange(OpenFork(partyId, dealt, now));
        }
        TakenHit? taken = null;
        if (dealt == null)
        {
            taken = _dungeon.TakeHit(stream.OwnerId, HitReason.WrongAnswer, now, answer.ResponseTime);
            events.Add(new AdventurerHit(stream.OwnerId, taken));
        }
        if (_dungeon.Commentate(stream.OwnerId, answer, dealt, taken, now) is { } quip)
            events.Add(new QuerieSpoke(quip));

        _dungeon.AfterTurn(stream, now);
        return events;
    }

    /// <summary>A kill emptied the room before the floor's mini game: everyone in the party starts their go at it.</summary>
    private IEnumerable<MatchEvent> StartMinigames(string partyId, DealtHit kill, DateTimeOffset now)
    {
        var events = new List<MatchEvent>();
        foreach (var player in _dungeon!.StartMinigames(partyId, kill, now))
        {
            events.Add(new MinigameStarted(player.OwnerId, player.Minigame!.Kind));
            events.AddRange(QuerieOnMinigame(player.OwnerId, MinigameBeat.Start, player.Minigame.IntroAt)); // said as its intro comes up
        }
        return events;
    }

    /// <summary>Q.U.E.R.I.E.'s remark on a moment in someone's mini game, if he has one (see <see cref="DungeonRun.CommentateMinigame"/>).</summary>
    private IEnumerable<MatchEvent> QuerieOnMinigame(string ownerId, MinigameBeat beat, DateTimeOffset at) =>
        _dungeon!.CommentateMinigame(ownerId, beat, at) is { } quip ? [new QuerieSpoke(quip)] : [];

    /// <summary>An answer button in a mini game, timed by when it was pressed (the needle's where it was then).</summary>
    private IReadOnlyList<MatchEvent> PlayMinigame(string ownerId, ButtonPress press)
    {
        var result = _dungeon!.PlayMinigame(ownerId, press.AnswerIndex, press.PressedAt);
        if (result == MinigamePress.Ignored)
            return NothingHappened;
        Version++;
        return MinigamePressEvents(ownerId, result, press.PressedAt);
    }

    /// <summary>
    /// What a mini game press (or one of a special room's own clocks running out, at <paramref name="at"/>) is heard as:
    /// its sound, a chest's power-up found, and Q.U.E.R.I.E.'s remark if he has one.
    /// </summary>
    private List<MatchEvent> MinigamePressEvents(string ownerId, MinigamePress result, DateTimeOffset at)
    {
        var game = _dungeon!.FindAdventurer(ownerId)?.Minigame;
        var showsIn = result is MinigamePress.Won or MinigamePress.Cleared ? game?.WinPauseSeconds ?? 0 : 0;
        MinigameBeat? beat = result switch
        {
            MinigamePress.Won => MinigameBeat.Won,
            MinigamePress.Lost => MinigameBeat.Lost,
            MinigamePress.Left => MinigameBeat.Left,
            MinigamePress.Hit or MinigamePress.Cleared => MinigameBeat.Hit,
            MinigamePress.Miss => MinigameBeat.Miss,
            _ => null, // a nudge (a tuner bar): nothing to say
        };
        List<MatchEvent> events = [new MinigamePlayed(ownerId, result, showsIn)];
        if (result == MinigamePress.Won && game is TreasureRoom { Prize: { } prize })
            events.Add(new PowerUpFound(ownerId, prize)); // the chest's power-up, in their hands now
        // A win's remark lands with the win showing (a moment after the press, for some games).
        var saidAt = beat == MinigameBeat.Won ? at + TimeSpan.FromSeconds(showsIn) : at;
        if (beat is { } said)
            events.AddRange(QuerieOnMinigame(ownerId, said, saidAt));
        return events;
    }

    /// <summary>A kill brought up a boss with a fork before it: everyone in the party there is at the fork, its doors up after the boss's entrance.</summary>
    private IEnumerable<MatchEvent> OpenFork(string partyId, DealtHit kill, DateTimeOffset now)
    {
        var events = new List<MatchEvent>();
        foreach (var voter in _dungeon!.OpenFork(partyId, kill, now))
        {
            events.Add(new ForkOpened(voter.OwnerId, voter.Fork!));
            if (_dungeon.CommentateFork(voter.OwnerId, voter.Fork!.OpensAt) is { } quip)
                events.Add(new QuerieSpoke(quip)); // said as the doors come up
        }
        return events;
    }

    /// <summary>An answer button at a fork: a vote for the door it's under (A the first, B the second). Everyone's voted: it's decided.</summary>
    private IReadOnlyList<MatchEvent> VoteDoor(string ownerId, ButtonPress press)
    {
        var fork = _dungeon!.FindAdventurer(ownerId)!.Fork!;
        if (press.IsAction || !_dungeon.VoteDoor(ownerId, press.AnswerIndex, press.PressedAt))
            return NothingHappened;
        Version++;
        List<MatchEvent> events = [new DoorVoted(ownerId, press.AnswerIndex)];
        if (fork.Taken is { } taken)
            events.Add(new ForkDecided(fork.PartyId, taken, fork.Room!.Value));
        return events;
    }

    /// <summary>
    /// Arcade clock time spent with the clock stopped so far (mini games, reward picks, the opening), so screens can tell
    /// time earned from the clock being held: see <see cref="HoldTheClock"/>. With a clock per side, the side's that ends
    /// last (the one the room's screens show: <see cref="ShowLastSideClock"/>).
    /// </summary>
    public TimeSpan ClockHeldFor { get; private set; }

    /// <summary>
    /// While the clock is stopped: the time it shows (what was left when it stopped). Null while it runs. With a clock
    /// per side, the last side's, like <see cref="ClockHeldFor"/>.
    /// </summary>
    public TimeSpan? ClockStoppedAt { get; private set; }

    /// <summary>
    /// Dungeon: the opening after the intro (<see cref="DungeonSettings.OpeningBeatSeconds"/>), from the start of Playing
    /// until the first questions come up; the clock is held meanwhile. Null with none.
    /// </summary>
    public DateTimeOffset? OpeningFrom { get; private set; }
    public DateTimeOffset? OpeningEndsAt { get; private set; }

    private bool InOpening(DateTimeOffset now) => Phase == MatchPhase.Playing && now < OpeningEndsAt;

    /// <summary>
    /// How much of the time since the last tick was the opening (the clock waits for it): all of it while it plays, the
    /// part before it ended on the tick after it, then none. Exact, however far apart the ticks are.
    /// </summary>
    private TimeSpan OpeningShare(DateTimeOffset now)
    {
        if (Phase != MatchPhase.Playing || OpeningFrom is not { } from || OpeningEndsAt is not { } until || _lastTickAt >= until)
            return TimeSpan.Zero;
        var start = _lastTickAt > from ? _lastTickAt : from;
        var end = now < until ? now : until;
        return end > start ? end - start : TimeSpan.Zero;
    }

    /// <summary>
    /// While anyone is away from the fight (a mini game, a reward to pick: <see cref="DungeonRun.ClockStopped"/>), and
    /// through the opening, the arcade clock stands still: every tick pushes the end of Playing back by the time since the
    /// last one. Everything that checks the clock keeps working as normal, and screens show the time it stopped at.
    /// Returns <see cref="ClockHeld"/> when a clock stops or starts again: nothing else may happen on that tick, and the
    /// screens must still hear of it (a clock left counting on a screen, or frozen, until some other event comes).
    /// </summary>
    private IReadOnlyList<MatchEvent> HoldTheClock(DateTimeOffset now)
    {
        var sinceLastTick = now - _lastTickAt;
        var opening = OpeningShare(now);
        var changed = false;
        if (_partyClocks.Count > 0)
        {
            // A clock per side: each stands still only while one of its own is away; the others run on. All of them wait
            // for the opening.
            foreach (var clock in _partyClocks.Values)
            {
                var away = Phase == MatchPhase.Playing && _dungeon!.ClockStoppedFor(clock.PartyId);
                changed |= clock.Hold(away || InOpening(now), away ? sinceLastTick : opening, now);
            }
            if (Phase == MatchPhase.Playing)
            {
                PhaseEndsAt = LastSideEndsAt(now);
                changed |= ShowLastSideClock();
            }
        }
        else
        {
            var everyoneAway = Phase == MatchPhase.Playing && _dungeon?.ClockStopped == true;
            var held = everyoneAway ? sinceLastTick : opening;
            if (held > TimeSpan.Zero)
            {
                PhaseEndsAt += held;
                ClockHeldFor += held;
            }
            var stopped = everyoneAway || InOpening(now);
            if (stopped != (ClockStoppedAt != null))
            {
                ClockStoppedAt = stopped ? PhaseEndsAt - now : null;
                changed = true;
            }
        }
        if (!changed)
            return NothingHappened;
        Version++;
        return [new ClockHeld()];
    }

    /// <summary>
    /// With a clock per side, the room's screens (main screen, kiosk) show the side's that ends last (Playing lasts until
    /// then): it stands still while that side's does, and its held time is that side's, so a hold there doesn't look like
    /// time earned. True if the room's clock just stopped or started.
    /// </summary>
    private bool ShowLastSideClock()
    {
        var last = _partyClocks.Values.Where(c => !c.IsDone).MaxBy(c => c.EndsAt);
        if (last == null)
            return false;
        var wasStopped = ClockStoppedAt != null;
        ClockHeldFor = last.HeldFor;
        ClockStoppedAt = last.StoppedLeft;
        return wasStopped != (ClockStoppedAt != null);
    }

    /// <summary>A party cleared a floor: whoever in it answered enough of the floor right is offered rewards.</summary>
    private IEnumerable<MatchEvent> OfferRewards(string partyId, DateTimeOffset now) =>
        _dungeon!.OpenRewards(partyId, now).Select(a => new RewardOffered(a.OwnerId, a.Offer!)).ToList();

    /// <summary>
    /// An answer button picks a reward (<paramref name="choice"/>, 0-based), or time ran out (null: one is picked for
    /// them). A Time reward, and the time spent choosing, go on the clock.
    /// </summary>
    private IReadOnlyList<MatchEvent> ChooseReward(string ownerId, int? choice, DateTimeOffset now)
    {
        if (_dungeon!.ChooseReward(ownerId, choice, now) is not { } pick)
            return NothingHappened;

        AddTime(PartyOf(ownerId), pick.ClockSeconds, now);
        Version++;
        return [new RewardChosen(ownerId, pick.Taken)];
    }

    /// <summary>The action button: uses the power-up the owner holds, if any (a Time Crystal adds to the clock).</summary>
    private IReadOnlyList<MatchEvent> UsePowerUp(string ownerId, DateTimeOffset now)
    {
        if (_dungeon?.UsePowerUp(ownerId, now, LeadingRivalOf(ownerId)) is not { } use)
            return NothingHappened;

        if (use.PowerUp == PowerUp.TimeCrystal)
            AddTime(PartyOf(ownerId), use.Amount, now);

        Version++;
        List<MatchEvent> events = [new PowerUpUsed(ownerId, use)];
        if (use.Revived)
            events.Add(new AdventurerGotUp(use.TargetOwnerId));
        return events;
    }

    /// <summary>
    /// Where a Fog Bomb or Tiny Hourglass goes: the rival (an answer owner in another party: a racer, or the other
    /// team in a battle) with the most points who can take it (<see cref="DungeonRun.CanBeSabotaged"/>), or null.
    /// The scores are the match's, so the engine picks; the dungeon only applies it.
    /// </summary>
    private string? LeadingRivalOf(string ownerId)
    {
        if (_dungeon?.FindAdventurer(ownerId) is not { } user)
            return null;
        return Roster.Players
            .Select(player => (player.Tally.Score, Adventurer: _dungeon.FindAdventurer(Mode.GetAnswerOwnerId(player))))
            .Where(x => x.Adventurer is { } rival && rival.PartyId != user.PartyId && _dungeon.CanBeSabotaged(rival))
            .OrderByDescending(x => x.Score)
            .Select(x => x.Adventurer!.OwnerId)
            .FirstOrDefault();
    }

    /// <summary>
    /// Dev tools: hands the player at a station a power-up (replacing any they held). Does nothing
    /// outside Playing, outside Dungeon format, or for a station not in this match.
    /// </summary>
    public IReadOnlyList<MatchEvent> GivePowerUp(string stationId, PowerUp powerUp)
    {
        var player = Roster.FindPlayer(stationId);
        if (_dungeon == null || Phase != MatchPhase.Playing || player == null)
            return NothingHappened;

        var ownerId = Mode.GetAnswerOwnerId(player);
        _dungeon.GivePowerUp(ownerId, powerUp);
        Version++;
        return [new PowerUpFound(ownerId, powerUp)];
    }

    /// <summary>
    /// Dev tools: hands the player at a station a floor reward, as if they'd picked it (a Time reward adds to the
    /// clock). Does nothing outside Playing, outside Dungeon format, or for a station not in this match.
    /// </summary>
    public IReadOnlyList<MatchEvent> GiveReward(string stationId, Reward reward, DateTimeOffset now)
    {
        var player = Roster.FindPlayer(stationId);
        if (_dungeon == null || Phase != MatchPhase.Playing || player == null)
            return NothingHappened;

        var ownerId = Mode.GetAnswerOwnerId(player);
        var (taken, seconds) = _dungeon.GiveReward(ownerId, reward, now);
        AddTime(PartyOf(ownerId), seconds, now);
        Version++;
        return [new RewardChosen(ownerId, taken)];
    }

    /// <summary>With hero photos on by default, a moment to see yourself on camera before the countdown starts.</summary>
    public static readonly TimeSpan PhotoLead = TimeSpan.FromSeconds(1);

    /// <summary>Hero photos: a Dungeon game, and the venue allows them (<see cref="DungeonSettings.HeroPhotos"/>).</summary>
    public bool OffersPhotos => _dungeon != null && Settings.Dungeon.HeroPhotos;

    /// <summary>
    /// When photos are asked for first (<see cref="DungeonSettings.PhotoByDefault"/> off): the intro takes a yes
    /// until this time, the last moment the whole countdown still fits in it, so the photo never covers the
    /// first question. Null when there's no such offer.
    /// </summary>
    public DateTimeOffset? PhotoOfferEndsAt =>
        OffersPhotos && !Settings.Dungeon.PhotoByDefault && Phase == MatchPhase.Intro
            ? PhaseEndsAt - TimeSpan.FromSeconds(Settings.Dungeon.PhotoCountdownSeconds)
            : null;

    /// <summary>
    /// The action button in the intro. With a photo coming (or already taken) it says no: none this match,
    /// and any taken is dropped. Otherwise (photos asked for first) it says yes, while the countdown still fits.
    /// </summary>
    private IReadOnlyList<MatchEvent> PhotoButton(Player player, DateTimeOffset now)
    {
        // Settled in the lobby: a "ready" pressed twice must not take off the photo they just kept.
        if (!OffersPhotos || player.PhotoDeclined || player.PhotoFromLobby)
            return NothingHappened;

        if (player.PhotoAt != null || player.Photo > 0)
        {
            player.DeclinePhoto();
            Version++;
            return [new PhotoDeclined(player.StationId)];
        }

        if (PhotoOfferEndsAt is not { } offerEndsAt || now > offerEndsAt)
            return NothingHappened;
        // They pressed to say yes, so they're at a station with a camera: the countdown can be heard straight away.
        player.SchedulePhoto(now + TimeSpan.FromSeconds(Settings.Dungeon.PhotoCountdownSeconds), cameraOn: true);
        Version++;
        return [new PhotoAsked(player.StationId)];
    }

    /// <summary>
    /// The station's camera came on for a photo that's coming, so its countdown can be heard
    /// (<see cref="PhotoCountdown"/>). False if no photo is coming there.
    /// </summary>
    public bool PhotoCameraOn(string stationId)
    {
        var player = Roster.FindPlayer(stationId);
        if (player?.PhotoAt == null || IsFinished)
            return false;
        player.CameraOn();
        return true;
    }

    /// <summary>
    /// The station sent the hero photo it took (the server keeps the picture; the match only counts it, so
    /// screens know to fetch it). Only for a player who asked for one, once, and not once the match has finished.
    /// </summary>
    public IReadOnlyList<MatchEvent> PhotoTaken(string stationId)
    {
        var player = Roster.FindPlayer(stationId);
        if (player?.PhotoAt == null || player.Photo > 0 || IsFinished)
            return NothingHappened;

        player.PhotoArrived();
        Version++;
        return [new PhotoTaken(stationId)];
    }

    /// <summary>
    /// The arcade clock: pushes the end of Playing back. There's no cap: as long as they keep earning time,
    /// they keep playing.
    /// </summary>
    private void AddTime(string partyId, double seconds, DateTimeOffset now)
    {
        if (!EarnsTime || seconds <= 0)
            return;
        if (_partyClocks.GetValueOrDefault(partyId) is { } clock)
        {
            clock.Add(seconds, now); // a clock per side: only theirs
            PhaseEndsAt = LastSideEndsAt(clock.EndsAt);
            ShowLastSideClock();
            return;
        }
        PhaseEndsAt += TimeSpan.FromSeconds(seconds);
        // Held still (someone's away), the clock shows the time earned now, not when it runs again.
        if (ClockStoppedAt is { } left)
            ClockStoppedAt = left + TimeSpan.FromSeconds(seconds);
    }

    /// <summary>With a clock per side: when the last side still playing runs out (<paramref name="fallback"/> if none is).</summary>
    private DateTimeOffset LastSideEndsAt(DateTimeOffset fallback)
    {
        var playing = _partyClocks.Values.Where(c => !c.IsDone).ToList();
        return playing.Count == 0 ? fallback : playing.Max(c => c.EndsAt);
    }

    /// <summary>
    /// With a clock per side: the sides whose time just ran out, or who are all out of lives, are done (their monsters
    /// stop, their buttons go dead); the others play on. Playing ends once every side's done (<see cref="Tick"/>).
    /// </summary>
    private IEnumerable<MatchEvent> FinishSides(DateTimeOffset now)
    {
        var events = new List<MatchEvent>();
        foreach (var clock in _partyClocks.Values.Where(c => !c.IsDone && (now >= c.EndsAt || _dungeon!.PartyOut(c.PartyId))))
        {
            clock.Finish(now);
            _dungeon!.EndParty(clock.PartyId);
            Version++;
            events.Add(new SideFinished(clock.PartyId));
        }
        return events;
    }

    /// <summary>The side of an answer owner, for its clock.</summary>
    private string PartyOf(string ownerId) => _dungeon?.FindAdventurer(ownerId)?.PartyId ?? ownerId;

    /// <summary>
    /// A continue: a card swipe at any station in the match (or the operator giving one), paying for a second
    /// session. While the match waits on <see cref="MatchPhase.Continue"/>, everyone goes back to Playing on a
    /// fresh <see cref="DungeonSettings.ContinueSeconds"/> clock, on the same floor with the same HP. Ignored at
    /// any other time.
    /// </summary>
    public IReadOnlyList<MatchEvent> Continue(DateTimeOffset now)
    {
        if (Phase != MatchPhase.Continue)
            return NothingHappened;

        ContinuesUsed++;
        EnterPhase(MatchPhase.Playing, now, Settings.Dungeon.ContinueSeconds);
        _dungeon!.RestoreLives(); // a new paid session: everyone's lives back
        _dungeon.ResumePoison(now);
        foreach (var stream in _streams.Values)
        {
            stream.Start(now); // the question they were on shows again, with a fresh hourglass
            _dungeon!.Resume(stream, now);
        }
        return [new PhaseChanged(Phase)];
    }

    /// <summary>Dungeon games, when the clock has run out: continues are on. Each is a paid session of its own, so there's no limit.</summary>
    private bool CanContinue => EarnsTime && Settings.Dungeon.ContinueSeconds > 0;

    /// <summary>An owner's hourglass ran out: the monster attacks, and the question it was guarding is lost.</summary>
    private IReadOnlyList<MatchEvent> MonsterAttacks(string ownerId, DateTimeOffset now)
    {
        var stream = _streams[ownerId];
        var lost = new GivenAnswer(
            stream.OwnerId,
            stream.CurrentNumber,
            stream.CurrentQuestion,
            PressedByStationId: "",
            AnswerIndex: -1,
            IsCorrect: false,
            Points: 0,
            now,
            ResponseTime: now - stream.CurrentShownAt!.Value,
            TimedOut: true);
        stream.Record(lost, now + TimeSpan.FromSeconds(_dungeon!.BeatSecondsAfter(dealt: null)), _dungeon.DifficultyAfterAnswer(ownerId));

        var hit = _dungeon.TakeHit(ownerId, HitReason.TooSlow, now);
        var quip = _dungeon.Commentate(ownerId, lost, dealt: null, hit, now);
        _dungeon.AfterTurn(stream, now);
        Version++;
        return quip == null
            ? [new AnswerGiven(lost), new AdventurerHit(ownerId, hit)]
            : [new AnswerGiven(lost), new AdventurerHit(ownerId, hit), new QuerieSpoke(quip)];
    }

    /// <summary>Ends the match immediately (operator abort from the admin page).</summary>
    public IReadOnlyList<MatchEvent> Abort(DateTimeOffset now)
    {
        if (IsFinished)
            return NothingHappened;

        WasAborted = true;
        EnterPhase(MatchPhase.Finished, now, seconds: null);
        return [new PhaseChanged(MatchPhase.Finished), new MatchFinished(WasAborted: true)];
    }

    // ------------------------------------------------------------------
    // Phase flow (see MatchPhase for the diagram)
    // ------------------------------------------------------------------

    private IReadOnlyList<MatchEvent> AdvanceToNextPhase(DateTimeOffset now)
    {
        switch (Phase)
        {
            case MatchPhase.Intro:
                // Dungeon: the opening first (the hero runs into the first room), with the clock held; then the questions.
                var opening = _dungeon != null ? Settings.Dungeon.OpeningBeatSeconds : 0;
                if (opening > 0)
                {
                    OpeningFrom = now;
                    OpeningEndsAt = now + TimeSpan.FromSeconds(opening);
                }
                foreach (var stream in _streams.Values)
                    stream.Start(OpeningEndsAt ?? now);
                _dungeon?.Start(now);
                EnterPhase(MatchPhase.Playing, now, RoundSeconds);
                // Several sides (a race, a team battle): each gets its own clock, starting the same.
                if (EarnsTime && _dungeon!.PartyIds.Count > 1)
                    foreach (var partyId in _dungeon.PartyIds)
                        _partyClocks[partyId] = new PartyClock(partyId, PhaseEndsAt);
                // The clock stands still through the opening: the first Playing snapshot already says so.
                if (OpeningEndsAt != null)
                {
                    foreach (var clock in _partyClocks.Values)
                        clock.Hold(stopped: true, held: TimeSpan.Zero, now);
                    if (_partyClocks.Count > 0)
                        ShowLastSideClock();
                    else
                        ClockStoppedAt = PhaseEndsAt - now;
                }
                return [new PhaseChanged(Phase)];

            case MatchPhase.Playing:
                _dungeon?.Stop();
                if (CanContinue && _partyClocks.Count == 0) // a race or a battle has no continue: each side was done in turn
                {
                    EnterPhase(MatchPhase.Continue, now, Settings.Dungeon.ContinueCountdownSeconds);
                    return [new PhaseChanged(Phase)];
                }
                EnterPhase(MatchPhase.Results, now, Settings.ResultsSeconds);
                return [new PhaseChanged(Phase)];

            case MatchPhase.Continue: // nobody swiped in time
                EnterPhase(MatchPhase.Results, now, Settings.ResultsSeconds);
                return [new PhaseChanged(Phase)];

            case MatchPhase.Results:
                EnterPhase(MatchPhase.Finished, now, seconds: null);
                return [new PhaseChanged(Phase), new MatchFinished(WasAborted: false)];

            default:
                return NothingHappened;
        }
    }

    /// <param name="seconds">How long the phase lasts; null = no time limit.</param>
    private void EnterPhase(MatchPhase phase, DateTimeOffset now, double? seconds)
    {
        Phase = phase;
        PhaseStartedAt = now;
        PhaseEndsAt = seconds == null ? DateTimeOffset.MaxValue : now + TimeSpan.FromSeconds(seconds.Value);
        Version++;
    }
}
