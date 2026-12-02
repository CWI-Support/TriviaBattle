using TriviaBattle.Core.Dungeon.Minigames;
namespace TriviaBattle.Core.Dungeon;

/// <summary>
/// One answer owner in a Dungeon-format match: a player, or a team in 2v2 Group (teammates share
/// one question there, so they are one adventurer). They fight their party's monster (see
/// <see cref="Delve"/>) with their own hit points, streak and hourglass.
///
/// This class only keeps the adventurer's state; the rules that change it are in <see cref="DungeonRun"/>.
/// Not thread-safe; the engine is only ever called by one thread at a time.
/// </summary>
public sealed class Adventurer
{
    /// <param name="lives">How many times they can be downed and get up (the last downing puts them out); 0 = no limit.</param>
    public Adventurer(string ownerId, string partyId, int maxHp, HeroClass heroClass = HeroClass.Tank, int lives = 0)
    {
        MaxLives = lives;
        Lives = lives;
        OwnerId = ownerId;
        PartyId = partyId;
        MaxHp = maxHp;
        StartingMaxHp = maxHp;
        Hp = maxHp;
        Class = heroClass;
    }

    /// <summary>Lives left, of <see cref="MaxLives"/> (0 there = no limit). Each downing costs one.</summary>
    public int Lives { get; private set; }

    public int MaxLives { get; }

    /// <summary>Downed on their last life: they don't get up (until a continue brings them back with all their lives).</summary>
    public bool IsOut => MaxLives > 0 && Lives <= 0;

    /// <summary>What they can do in a fight: the hero they picked (see <see cref="HeroClass"/>).</summary>
    public HeroClass Class { get; }

    /// <summary>The answer owner: a station id, or a team id in 2v2 Group.</summary>
    public string OwnerId { get; }

    /// <summary>The party they fight with (whose <see cref="Delve"/> they're on): their team, or just themselves.</summary>
    public string PartyId { get; }

    public int Hp { get; private set; }
    public int MaxHp { get; private set; }

    /// <summary>Their max HP when the match started (Vitality rewards add a share of this).</summary>
    public int StartingMaxHp { get; }

    /// <summary>Correct answers in a row.</summary>
    public int Streak { get; private set; }

    /// <summary>When the monster attacks unless answered first. Null while the hourglass is stopped.</summary>
    public DateTimeOffset? AttackAt { get; private set; }
    public DateTimeOffset? AttackStartedAt { get; private set; }

    /// <summary>Set while downed (buttons dead); null otherwise.</summary>
    public DateTimeOffset? DownedUntil { get; private set; }

    public bool IsDowned => DownedUntil != null;

    /// <summary>While downed in a party: teammates' right answers so far towards reviving them.</summary>
    public int ReviveProgress { get; private set; }

    /// <summary>When they last answered right (party combos need everyone's to be recent).</summary>
    public DateTimeOffset? LastCorrectAt { get; private set; }

    /// <summary>The last hit they landed themselves. A teammate may have hit the party's monster since.</summary>
    public DealtHit? LastDealt { get; private set; }

    /// <summary>The last hit they took. <see cref="TakenHit.Number"/> counts up so screens can tell a new hit from an old one.</summary>
    public TakenHit? LastTaken { get; private set; }

    /// <summary>The power-up they're holding, for the action button. One at a time.</summary>
    public PowerUp? Held { get; private set; }

    /// <summary>A Fireball is ready: their next right answer does extra damage.</summary>
    public bool FireballReady { get; private set; }

    /// <summary>A Shield is up: the next hit they take does no damage.</summary>
    public bool Shielded { get; private set; }

    /// <summary>A Mirror Shield is up: the next hit they take does no damage and bounces back (see DungeonRun).</summary>
    public bool Mirrored { get; private set; }

    /// <summary>Lucky Dice are ready: their next right answer rolls them (double damage, or none).</summary>
    public bool DiceReady { get; private set; }

    /// <summary>A Freeze: their hourglass doesn't run until then.</summary>
    public DateTimeOffset? FrozenUntil { get; private set; }

    /// <summary>A 50/50: the answers taken away from their question number <see cref="HiddenOnQuestion"/>.</summary>
    public IReadOnlyList<int> HiddenAnswers { get; private set; } = [];
    public int HiddenOnQuestion { get; private set; }

    /// <summary>The last power-up they used. Its Number counts up so screens can tell a new use from an old one.</summary>
    public PowerUpUse? LastPowerUp { get; private set; }

    /// <summary>A Warlock: the question number their patron's offer was decided for (decided once per question).</summary>
    public int RevealDecidedFor { get; private set; }

    /// <summary>A Warlock: their patron will show the right answer to that question as the hourglass runs low.</summary>
    public bool RevealComing { get; private set; }

    /// <summary>A Warlock: when their patron shows it, on the hourglass running now (null: not coming, or it's stopped).</summary>
    public DateTimeOffset? RevealAt { get; private set; }

    /// <summary>A Warlock: the question number their patron has shown the right answer to (0 = none).</summary>
    public int RevealedOnQuestion { get; private set; }

    // Floor rewards (see Reward): how they're doing on this floor, what's on offer after its boss, what they've got.

    private readonly List<RewardTaken> _rewards = [];

    /// <summary>Their answers on the floor they're on so far (the floor's reward needs enough of them right).</summary>
    public FloorTrial Trial { get; private set; } = new(1, 0, 0);

    /// <summary>How they did on the last floor cleared, and whether it earned a reward (null before the first is cleared).</summary>
    public FloorTrial? LastTrial { get; private set; }

    /// <summary>Rewards they're choosing between now (their question waits meanwhile), or null.</summary>
    public RewardOffer? Offer { get; private set; }

    public bool IsChoosing => Offer != null;

    /// <summary>The mini game they're playing (from its intro until the moment after it ends), or null.</summary>
    public Minigame? Minigame { get; private set; }

    /// <summary>Mini games they've won.</summary>
    public int MinigamesWon { get; private set; }

    /// <summary>
    /// The fork they're at, before a boss (their party's: <see cref="Dungeon.Fork"/>), from the doors coming up until the
    /// room behind the one taken starts; null otherwise.
    /// </summary>
    public Fork? Fork { get; private set; }

    /// <summary>
    /// Their party getting back together (<see cref="Dungeon.Regroup"/>) after a floor's rewards, a mini game or a fork's
    /// room, until they've all gone on together: doing their part, or waiting for the ones who still are. Null otherwise.
    /// </summary>
    public Regroup? Regroup { get; private set; }

    /// <summary>When they last arrived on a floor with their party (a regroup's arrival began), or null: the screens play it then.</summary>
    public DateTimeOffset? ArrivedAt { get; private set; }

    /// <summary>
    /// Away from the fight: choosing a reward, at a fork, playing a mini game (a special room is one), or waiting for their
    /// party to finish theirs (a regroup). Their question waits, the monster's hourglass stops, and the arcade clock stops
    /// for everyone (DungeonRun.ClockStopped).
    /// </summary>
    public bool IsAway => IsChoosing || Regroup != null || Minigame != null || Fork != null;

    /// <summary>In a regroup and done with their part (no mini game left to play, no reward to pick): waiting for the rest.</summary>
    public bool IsWaitingForParty => Regroup != null && !IsChoosing && Minigame == null && Fork == null;

    /// <summary>In a regroup, when their wait for the rest began (their waiting screen came up); null while they're still busy.</summary>
    public DateTimeOffset? WaitingSince { get; private set; }

    /// <summary>Into their party's regroup; already done with their part, they wait from <paramref name="waitingFrom"/>.</summary>
    public void JoinRegroup(Regroup regroup, DateTimeOffset? waitingFrom = null)
    {
        Regroup = regroup;
        WaitingSince = waitingFrom;
    }

    /// <summary>Done with their part of a regroup: they wait for the rest from <paramref name="at"/> (after a pick, once its moment has played).</summary>
    public void WaitFrom(DateTimeOffset at) => WaitingSince = at;

    /// <summary>Their party's arrival on the next floor began at <paramref name="at"/> (they're still in the regroup until it ends).</summary>
    public void Arrive(DateTimeOffset at) => ArrivedAt = at;

    /// <summary>They've gone on with their party: back to the fight.</summary>
    public void LeaveRegroup()
    {
        Regroup = null;
        WaitingSince = null;
    }

    public void ArriveAtFork(Fork fork) => Fork = fork;

    /// <summary>On through the door taken, into the room behind it; the boss waits after it.</summary>
    public void LeaveFork()
    {
        Fork = null;
        BossAfterRoom = true;
    }

    /// <summary>They went through a fork's door: the boss's entrance plays when the room behind it is over (DungeonRun.MinigamesDue).</summary>
    public bool BossAfterRoom { get; private set; }

    /// <summary>
    /// When the boss's entrance after a fork's room began, as a boss beat does (BossCurtainSeconds before it was shown:
    /// the snapshot's beat starts then); null when there's been none (or battle beats are off).
    /// </summary>
    public DateTimeOffset? BossEntranceAt { get; private set; }

    /// <summary>The room's over and the boss makes its entrance: a boss beat that began at <paramref name="beatStart"/> (null: no beat).</summary>
    public void BossEnters(DateTimeOffset? beatStart)
    {
        BossAfterRoom = false;
        BossEntranceAt = beatStart;
    }

    public void StartMinigame(Minigame minigame) => Minigame = minigame;

    /// <summary>The mini game's over (its result has been shown): back to the fight.</summary>
    public void EndMinigame()
    {
        if (Minigame?.Won == true)
            MinigamesWon++;
        Minigame = null;
    }

    /// <summary>Every reward they've picked, in order.</summary>
    public IReadOnlyList<RewardTaken> Rewards => _rewards;

    public RewardTaken? LastReward => _rewards.Count > 0 ? _rewards[^1] : null;

    /// <summary>Q.U.E.R.I.E.'s latest remark on their screen: about them, or (a party callout) about a teammate.</summary>
    public Quip? LastQuip { get; private set; }

    public void Hear(Quip quip) => LastQuip = quip;

    /// <summary>How many times they've picked this reward (they stack).</summary>
    public int Has(Reward reward) => _rewards.Count(r => r.Reward == reward);

    /// <summary>Last Stands still to come: the next hit that would down them leaves them on 1 HP instead.</summary>
    public int LastStands { get; private set; }

    /// <summary>A question answered on <paramref name="floor"/> (right, wrong or too slow). A new floor starts a fresh count.</summary>
    public void CountAnswer(int floor, bool right)
    {
        var trial = Trial.Floor == floor ? Trial : new FloorTrial(floor, 0, 0);
        Trial = trial with { Right = trial.Right + (right ? 1 : 0), Answered = trial.Answered + 1 };
    }

    /// <summary>
    /// Their party cleared <paramref name="floor"/>: was enough of it right (at least <paramref name="accuracy"/> of
    /// their answers on it)? The count starts again for the next floor.
    /// </summary>
    public FloorTrial EndFloor(int floor, double accuracy)
    {
        var trial = Trial.Floor == floor ? Trial : new FloorTrial(floor, 0, 0);
        var earned = trial.Answered > 0 && trial.Right >= accuracy * trial.Answered - 1e-9;
        LastTrial = trial with { Earned = earned };
        Trial = new FloorTrial(floor + 1, 0, 0);
        return LastTrial;
    }

    public void OfferRewards(RewardOffer offer) => Offer = offer;

    /// <summary>
    /// A reward is theirs (picked from an offer, or handed over by the dev tools). Most of the rules read it from
    /// <see cref="Rewards"/> (see DungeonRun); a Last Stand is counted here.
    /// </summary>
    /// <param name="amount">What its card said it gives (kept for the screens).</param>
    /// <param name="floor">The floor it was earned on.</param>
    public RewardTaken TakeReward(Reward reward, double amount, int floor, DateTimeOffset now, bool picked,
        RewardOffer? offer = null, int? choice = null)
    {
        var taken = new RewardTaken(_rewards.Count + 1, reward, amount, floor, now, picked, offer, choice);
        _rewards.Add(taken);
        if (reward == Dungeon.Reward.LastStand)
            LastStands++;
        return taken;
    }

    /// <summary>They've picked: the offer's gone.</summary>
    public void CloseOffer() => Offer = null;

    /// <summary>A Vitality reward: more max HP, and healed to full (unless they're down: they get up at full anyway).</summary>
    public void RaiseMaxHp(int amount)
    {
        MaxHp += amount;
        if (!IsDowned)
            Hp = MaxHp;
    }

    /// <summary>A Continue: the time to pick starts again, so nobody comes back to a reward picked for them.</summary>
    public void ExtendOffer(DateTimeOffset now, double pickSeconds)
    {
        if (Offer != null)
            Offer = Offer with { OpensAt = now, EndsAt = now + TimeSpan.FromSeconds(pickSeconds) };
    }

    /// <summary>
    /// The last kill they watched rather than landed: a teammate's blow, or the party's poison. Their question waited
    /// for its kill beat, so every screen in the party plays the kill at the same moment (see DungeonRun.PartyKilled).
    /// Null if they haven't watched one.
    /// </summary>
    public WatchedKill? WatchedKill { get; private set; }

    public void Watched(DealtHit kill, string? byOwnerId, DateTimeOffset now) => WatchedKill = new WatchedKill(kill, byOwnerId, now);

    /// <summary>The boss their charge cycle is against (each adventurer has their own cycle, as each has their own questions).</summary>
    private Foe? _chargingBoss;
    private int _bossCharge;

    /// <summary>The step of a boss's charge cycle for their question now (0 = weak; a boss they haven't faced yet starts at 0).</summary>
    public int ChargeAgainst(Foe boss) => _chargingBoss == boss ? _bossCharge : 0;

    /// <summary>
    /// They answered (or ran out of time) against this boss: its charge moves on a step, or after the last step
    /// (full charge, whatever the answer) starts over.
    /// </summary>
    public void ChargeUp(Foe boss, int steps)
    {
        var step = ChargeAgainst(boss);
        _chargingBoss = boss;
        _bossCharge = step >= steps - 1 ? 0 : step + 1;
    }

    /// <summary>Turns the hourglass over: the monster attacks after <paramref name="attackSeconds"/>.</summary>
    public void StartHourglass(DateTimeOffset now, double attackSeconds)
    {
        if (TinyHourglassNext)
        {
            attackSeconds /= 2; // a rival's Tiny Hourglass came while it was stopped: this one's theirs
            TinyHourglassNext = false;
        }
        AttackStartedAt = now;
        AttackAt = now + TimeSpan.FromSeconds(attackSeconds);
    }

    public void StopHourglass()
    {
        AttackStartedAt = null;
        AttackAt = null;
        RevealAt = null; // planned again when it turns over
    }

    public bool IsAttackDue(DateTimeOffset now) => AttackAt != null && now >= AttackAt;

    /// <summary>The hourglass's last seconds counted down so far: the run-out time they were for, and the last one counted.</summary>
    private (DateTimeOffset At, int Second)? _countedDown;

    /// <summary>
    /// The hourglass's countdown: in its last <paramref name="from"/> seconds, each whole second left as it's reached
    /// (3, then 2, then 1), once each; null otherwise. A fresh hourglass (a new AttackAt) counts down again.
    /// </summary>
    public int? CountDown(DateTimeOffset now, int from)
    {
        if (AttackAt is not { } at || from <= 0)
            return null;
        var left = (int)Math.Ceiling((at - now).TotalSeconds);
        if (left < 1 || left > from)
            return null;
        if (_countedDown is { } done && done.At == at && done.Second <= left)
            return null;
        _countedDown = (at, left);
        return left;
    }

    /// <summary>A correct answer: one more in the streak. Returns the streak including this one.</summary>
    public int AddToStreak() => ++Streak;

    public void Landed(DealtHit hit, DateTimeOffset now)
    {
        LastDealt = hit;
        LastCorrectAt = now;
    }

    /// <summary>A teammate answered right while they're down. Returns the progress so far.</summary>
    public int AddReviveProgress() => ++ReviveProgress;

    /// <summary>Their downed time ends sooner (the whole party is down, so everyone gets up quickly).</summary>
    public void ShortenDowned(DateTimeOffset until)
    {
        if (!IsOut && DownedUntil > until)
            DownedUntil = until;
    }

    /// <summary>
    /// The monster hits them, ending the streak. At 0 HP they're downed for <paramref name="downedSeconds"/>.
    /// A Mirror Shield or a Shield takes the whole hit instead (and the streak survives), then it's gone: the Mirror
    /// Shield first, when both are up (it's the hit's <see cref="TakenHit.Mirrored"/>: DungeonRun bounces it back).
    /// </summary>
    /// <param name="encounter">The monster hitting them, with its damage for that floor.</param>
    /// <param name="damageTaken">The share of the monster's damage they take (their class's DamageTaken), rounded.</param>
    /// <param name="patronPrice">A Warlock's slow answer: what their patron already took (recorded on the hit).</param>
    /// <param name="charged">A boss at full charge landed its big blow (recorded on the hit; the damage is already in damageTaken).</param>
    public TakenHit TakeHit(Encounter encounter, HitReason reason, DateTimeOffset now, double downedSeconds, double damageTaken = 1, int patronPrice = 0,
        bool charged = false)
    {
        var mirrored = Mirrored;
        var blocked = mirrored || Shielded;
        if (mirrored)
            Mirrored = false;
        else
            Shielded = false;
        var damage = blocked ? 0 : (int)Math.Round(encounter.Damage * damageTaken);
        if (!blocked)
            Streak = 0;

        // A Last Stand (a floor reward): the hit that would down them leaves them on 1 HP instead, once.
        var lastStand = damage >= Hp && Hp > 1 && LastStands > 0;
        if (lastStand)
        {
            LastStands--;
            damage = Hp - 1;
        }
        Hp = Math.Max(0, Hp - damage);

        var downed = Hp == 0;
        if (downed)
        {
            if (MaxLives > 0)
                Lives--;
            // Out of lives: down for good (DateTimeOffset.MaxValue), until a continue.
            DownedUntil = IsOut ? DateTimeOffset.MaxValue : now + TimeSpan.FromSeconds(downedSeconds);
            ReviveProgress = 0;
            StopHourglass();
        }

        LastTaken = new TakenHit((LastTaken?.Number ?? 0) + 1, damage, reason, downed, encounter.Monster.Name, encounter.Monster.Sprite, Hp, blocked, patronPrice,
            charged && !blocked, lastStand, downed && IsOut, mirrored);
        return LastTaken;
    }

    /// <summary>The hit just taken, completed with what it did to the monster (a Mirror Shield's bounce, a Vampiric's drink).</summary>
    public void Complete(TakenHit hit)
    {
        if (LastTaken?.Number == hit.Number)
            LastTaken = hit;
    }

    /// <summary>
    /// The hot potato blew up in their hands: it takes up to <paramref name="amount"/> HP, but never downs them (it
    /// stops at 1 HP, like a Warlock's patron). Returns what it took.
    /// </summary>
    public int Blast(int amount) => PayPatron(amount);

    /// <summary>Picks up a power-up (or is handed one), replacing any they held.</summary>
    public void PickUp(PowerUp powerUp) => Held = powerUp;

    /// <summary>Lets go of the power-up they're holding, to use it.</summary>
    public void DropHeld() => Held = null;

    public void ReadyFireball() => FireballReady = true;

    /// <summary>Their right answer is the fireball. Returns true if one was ready (it's used up).</summary>
    public bool ThrowFireball()
    {
        var ready = FireballReady;
        FireballReady = false;
        return ready;
    }

    public void RaiseShield() => Shielded = true;

    public void RaiseMirror() => Mirrored = true;

    public void ReadyDice() => DiceReady = true;

    /// <summary>Their right answer rolls the dice. Returns true if they were ready (they're used up; DungeonRun rolls them).</summary>
    public bool TakeDice()
    {
        var ready = DiceReady;
        DiceReady = false;
        return ready;
    }

    public void Freeze(DateTimeOffset until) => FrozenUntil = until;

    public void HideAnswers(int questionNumber, IReadOnlyList<int> answers)
    {
        HiddenOnQuestion = questionNumber;
        HiddenAnswers = answers;
    }

    /// <summary>Heals up to <paramref name="amount"/>, never past their max. Returns how much it healed.</summary>
    public int Heal(int amount)
    {
        var healed = Math.Min(amount, MaxHp - Hp);
        Hp += healed;
        return healed;
    }

    public PowerUpUse RecordPowerUp(PowerUp powerUp, string targetOwnerId, int amount, bool revived, bool blocked = false, bool reflected = false)
    {
        LastPowerUp = new PowerUpUse((LastPowerUp?.Number ?? 0) + 1, powerUp, targetOwnerId, amount, revived, blocked, reflected);
        return LastPowerUp;
    }

    // ------------------------------------------------------------------
    // Power-ups between players: a rival's sabotage, and Phone a Friend.
    // ------------------------------------------------------------------

    /// <summary>A rival's Fog Bomb: their answers are blurred from <see cref="FogFrom"/> until <see cref="FogUntil"/>.</summary>
    public DateTimeOffset? FogFrom { get; private set; }
    public DateTimeOffset? FogUntil { get; private set; }

    /// <summary>A rival's Tiny Hourglass is waiting for their next hourglass (it was stopped when it came): that one runs half as long.</summary>
    public bool TinyHourglassNext { get; private set; }

    /// <summary>A rival's Shuffle Hex is waiting for their question to have been up a moment (DungeonRun.HexesDue lands it).</summary>
    public bool HexPending { get; private set; }

    /// <summary>The question number a Shuffle Hex swapped the answers of (0 = none), and when: the screen plays the swap then.</summary>
    public int HexedQuestion { get; private set; }
    public DateTimeOffset? HexedAt { get; private set; }

    /// <summary>A rival's Cursed Question is waiting for their next question: it'll be a hard one (DungeonRun.DifficultyAfterAnswer).</summary>
    public bool CursePending { get; private set; }

    /// <summary>The question number a rival's Cursed Question made a hard one (0 = none): the screen marks it as cursed.</summary>
    public int CursedQuestion { get; private set; }

    /// <summary>The last rival's sabotage that came at them (null before the first).</summary>
    public Sabotage? LastSabotage { get; private set; }

    /// <summary>Phone a Friend: the teammate answering their question with them (null when there's no call).</summary>
    public string? CalledFriend { get; private set; }

    /// <summary>Phone a Friend: the teammate whose question they're answering (their own waits meanwhile), or null.</summary>
    public string? AnsweringFor { get; private set; }

    /// <summary>
    /// A rival's sabotage came at them: a Mirror Shield sends it back (and goes), or else a Shield soaks it (and goes),
    /// or else it lands. Returns which. A Mirror Shield goes first when both are up, as with a monster's blow.
    /// </summary>
    public SabotageOutcome MeetSabotage(PowerUp powerUp, string fromOwnerId, DateTimeOffset at)
    {
        var outcome = Mirrored ? SabotageOutcome.Reflected : Shielded ? SabotageOutcome.Blocked : SabotageOutcome.Landed;
        if (outcome == SabotageOutcome.Reflected)
            Mirrored = false;
        else if (outcome == SabotageOutcome.Blocked)
            Shielded = false;
        LastSabotage = new Sabotage((LastSabotage?.Number ?? 0) + 1, powerUp, fromOwnerId, outcome == SabotageOutcome.Blocked, at,
            Reflected: outcome == SabotageOutcome.Reflected);
        return outcome;
    }

    /// <summary>
    /// Their own sabotage came back at them off <paramref name="mirrorOwnerId"/>'s Mirror Shield: it lands, whatever they
    /// have up (no bouncing it back and forth).
    /// </summary>
    public void BouncedBack(PowerUp powerUp, string mirrorOwnerId, DateTimeOffset at) =>
        LastSabotage = new Sabotage((LastSabotage?.Number ?? 0) + 1, powerUp, mirrorOwnerId, Blocked: false, at, Bounced: true);

    public void Fog(DateTimeOffset from, DateTimeOffset until)
    {
        FogFrom = from;
        FogUntil = until;
    }

    /// <summary>A rival's Shuffle Hex landed: it swaps their answers once their question has been up a moment.</summary>
    public void Hex() => HexPending = true;

    /// <summary>
    /// The hex swapped the answers of their question <paramref name="questionNumber"/> (<paramref name="moved"/>: where each
    /// went). A 50/50 on it keeps the same answers crossed out, wherever they are now.
    /// </summary>
    public void Hexed(int questionNumber, IReadOnlyList<int> moved, DateTimeOffset at)
    {
        HexPending = false;
        HexedQuestion = questionNumber;
        HexedAt = at;
        if (HiddenOnQuestion == questionNumber)
            HiddenAnswers = HiddenAnswers.Select(old => moved[old]).ToList();
    }

    /// <summary>A rival's Cursed Question landed while their question was up: their next one is the cursed one.</summary>
    public void CurseNext() => CursePending = true;

    /// <summary>Their question <paramref name="questionNumber"/> is the cursed one (a hard one).</summary>
    public void Cursed(int questionNumber)
    {
        CursePending = false;
        CursedQuestion = questionNumber;
    }

    /// <summary>
    /// A Tiny Hourglass: the hourglass they're on (or the one waiting for their next question, after a battle beat)
    /// keeps its start and runs out in half the time it had left. Stopped (a lockout, a reward to pick), it's their next.
    /// </summary>
    public void HalveHourglass(DateTimeOffset now)
    {
        if (AttackAt is not { } at)
        {
            TinyHourglassNext = true;
            return;
        }
        var from = AttackStartedAt > now ? AttackStartedAt.Value : now;
        AttackAt = from + (at - from) / 2;
    }

    public void Call(string friendOwnerId) => CalledFriend = friendOwnerId;
    public void AnswerFor(string callerOwnerId) => AnsweringFor = callerOwnerId;

    /// <summary>The call's over (it was answered, the hourglass ran out, or one of them can't go on with it).</summary>
    public void HangUp()
    {
        CalledFriend = null;
        AnsweringFor = null;
    }

    /// <summary>
    /// A Warlock's slow answer: their patron takes up to <paramref name="amount"/> HP. It never downs them (it
    /// stops at 1 HP). Returns what it took.
    /// </summary>
    public int PayPatron(int amount)
    {
        var paid = Math.Min(amount, Hp - 1);
        if (paid <= 0)
            return 0;
        Hp -= paid;
        return paid;
    }

    /// <summary>A Warlock's patron decided, for question <paramref name="questionNumber"/>, whether it will show the answer.</summary>
    public void DecideReveal(int questionNumber, bool coming)
    {
        RevealDecidedFor = questionNumber;
        RevealComing = coming;
    }

    /// <summary>When the patron's answer shows on the hourglass that just turned over (null: not on this one).</summary>
    public void ScheduleReveal(DateTimeOffset? at) => RevealAt = at;

    /// <summary>Their patron shows them the right answer to the question they're on.</summary>
    public void Reveal(int questionNumber)
    {
        RevealedOnQuestion = questionNumber;
        RevealAt = null;
    }

    /// <summary>Back on their feet after being downed (their time ran out, or teammates revived them), at full HP.</summary>
    public void GetUp()
    {
        if (IsOut)
            return; // only a continue brings them back (RestoreLives)
        DownedUntil = null;
        ReviveProgress = 0;
        Hp = MaxHp;
    }

    /// <summary>A continue (a new paid session): all their lives back, and if they were out, back on their feet at full HP.</summary>
    public void RestoreLives()
    {
        var wasOut = IsOut;
        Lives = MaxLives;
        if (wasOut)
            GetUp();
    }
}
