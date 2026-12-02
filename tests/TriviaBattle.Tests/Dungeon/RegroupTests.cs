using TriviaBattle.Core.Dungeon;
using TriviaBattle.Core.Dungeon.Minigames;
using TriviaBattle.Core.Input;
using TriviaBattle.Core.Matches;
using TriviaBattle.Core.Modes;
using TriviaBattle.Core.Snapshots;

namespace TriviaBattle.Tests.Dungeon;

// Regrouping (see Regroup): when a party goes its own ways for a while (a floor's rewards, a mini game, the room behind a
// fork's door), whoever's done waits for the rest, and once the last is done (after a pick, once its own moment, 2.8 s,
// has played) the whole party goes on together, every screen at the same moment: after a floor's rewards they arrive on the
// next floor (the game's opening again), after a mini game they face the next monster, after a fork's room the boss makes
// its entrance. Here a party of three (Ann, Bob, Cat) clears floor 1: a rat (one hit), then a boss (two hits). Battle beats
// are off; so is the opening unless a test turns it on.
public class RegroupTests
{
    /// <summary>Floor 1: a rat (20 HP: one hit), then a boss (40 HP: two hits). Floor 2: a rat.</summary>
    public static readonly DungeonMap Map = new(
        [new DepthDef("d", "Depth", [new FloorDef(Rooms: [["rat"], ["boss"]]), new FloorDef(["rat"])])],
        [
            new MonsterDef("rat", "Rat", "rat", Hp: 20, Damage: 20, AttackSeconds: 10),
            new MonsterDef("boss", "Boss", "goblin-boss", Hp: 40, Damage: 20, AttackSeconds: 10, IsBoss: true),
        ]);

    private static readonly string[] Everyone = ["A1", "A2", "A3"];

    /// <summary>Ann, Bob and Cat (or the <paramref name="stations"/> given), one party, floor rewards on unless turned off.</summary>
    public static TestMatch Party(bool opening = false, DungeonMap? map = null, bool rewards = true, bool battleBeats = false, string[]? stations = null,
        QuerieLines? querie = null)
    {
        var settings = new MatchSettings { Format = GameFormat.Dungeon, MatchSeconds = 300, Dungeon = { PartyHpPerMember = 0, BossChargeSteps = 0 } };
        stations ??= Everyone;
        var match = new TestMatch(GameModeKind.TeamCombinedScore, settings, stations: stations, teams: [new TeamSetup("red", "Red", stations)],
            dungeon: map ?? Map, rewards: rewards, opening: opening, battleBeats: battleBeats, querie: querie);
        match.StartPlaying();
        if (opening)
            match.Wait(4.3); // the game's own opening
        return match;
    }

    /// <summary>Ann clears floor 1 on her own (the rat, then the boss's two hits): she earns a reward; Bob and Cat (no answers) don't.</summary>
    public static IReadOnlyList<MatchEvent> AnnClearsFloorOne(TestMatch match)
    {
        match.Press("A1", 0, afterSeconds: 4);
        match.Press("A1", 0, afterSeconds: 4);
        return match.Press("A1", 0, afterSeconds: 4);
    }

    /// <summary>Ann kills the rat, Cat hits the boss, Ann kills it: Ann and Cat earn a reward, Bob doesn't.</summary>
    private static IReadOnlyList<MatchEvent> AnnAndCatClearFloorOne(TestMatch match)
    {
        match.Press("A1", 0, afterSeconds: 4);
        match.Press("A3", 0, afterSeconds: 4);
        return match.Press("A1", 0, afterSeconds: 4);
    }

    private static YouView You(TestMatch match, string stationId) => SnapshotBuilder.Build(match.Engine, Viewer.Player(stationId)).You!;

    [Fact]
    public void While_one_picks_a_reward_the_rest_of_the_party_waits_for_them()
    {
        var match = Party();

        var events = AnnClearsFloorOne(match);

        Assert.Equal(["A1"], events.OfType<RewardOffered>().Select(e => e.OwnerId));
        foreach (var id in new[] { "A2", "A3" })
        {
            var waiting = match.AdventurerOf(id);
            Assert.True(waiting.IsWaitingForParty);
            Assert.Null(waiting.AttackAt); // the next floor's rat doesn't come at them meanwhile
            Assert.Null(You(match, id).Question);
        }
        Assert.Empty(match.Press("A2", 0, afterSeconds: 1)); // their buttons do nothing
        Assert.Empty(match.Press("A3", ButtonPress.Action, afterSeconds: 0));
        Assert.True(match.Engine.Dungeon!.ClockStopped);
        Assert.Empty(match.Wait(10).OfType<AdventurerHit>());
    }

    [Fact]
    public void The_waiting_screen_shows_who_is_still_picking_and_what_the_others_took()
    {
        var match = Party();
        AnnAndCatClearFloorOne(match);

        var before = You(match, "A2").Regroup!;
        Assert.Equal(2, before.Floor);
        Assert.Equal(Everyone, before.Party.Select(p => p.StationId));
        Assert.Equal([true, false, true], before.Party.Select(p => p.Choosing));
        Assert.Equal(match.AdventurerOf("A1").Offer!.EndsAt.ToUnixTimeMilliseconds(), before.Party[0].PickEndsAtMs);
        Assert.Null(before.ArrivesAtMs);

        var offer = match.AdventurerOf("A1").Offer!;
        match.Press("A1", 0, afterSeconds: 1.5);
        var after = You(match, "A2").Regroup!;

        Assert.Equal(offer.Choices[0], after.Party[0].Picked);
        Assert.False(after.Party[0].Choosing);
        Assert.True(after.Party[2].Choosing);
        Assert.Null(after.ArrivesAtMs); // Cat's still picking
        Assert.True(match.AdventurerOf("A1").IsWaitingForParty); // Ann, having picked, waits with Bob
        Assert.Equal("reward", You(match, "A1").Beat!.Kind);     // once her pick's own moment has played
        Assert.Null(You(match, "A1").Question);
        Assert.Empty(match.Press("A1", 0, afterSeconds: 3));
    }

    [Fact]
    public void Once_the_last_pick_is_in_the_whole_party_arrives_on_the_next_floor_together()
    {
        var match = Party();
        AnnAndCatClearFloorOne(match);
        match.Press("A1", 0, afterSeconds: 1.5);
        match.Press("A3", 0, afterSeconds: 2);
        var arrivesAt = match.Now + TimeSpan.FromSeconds(2.8); // Cat's pick's own moment first
        Assert.Equal(arrivesAt.ToUnixTimeMilliseconds(), You(match, "A2").Regroup!.ArrivesAtMs);

        Assert.Empty(match.Wait(2.7).OfType<PartyArrived>());
        var arrived = Assert.Single(match.Wait(0.1).OfType<PartyArrived>());

        Assert.Equal(2, arrived.Floor);
        Assert.All(Everyone, id =>
        {
            var adventurer = match.AdventurerOf(id);
            Assert.False(adventurer.IsAway);
            Assert.NotNull(adventurer.AttackAt); // the hourglass runs again
            Assert.Equal(arrivesAt, match.StreamOf(id).CurrentShownAt); // every question up at the same moment
            Assert.NotNull(You(match, id).Question);
            Assert.Null(You(match, id).Regroup);
        });
        Assert.Equal("Rat", match.DelveOf("A2").Encounter.Monster.Name);
        Assert.Contains(match.Press("A2", 0, afterSeconds: 1), e => e is MonsterHit);
    }

    [Fact]
    public void With_the_opening_on_the_arrival_is_the_opening_again_on_every_screen_and_the_clock_waits_for_it()
    {
        var match = Party(opening: true);
        AnnClearsFloorOne(match);
        match.Press("A1", 0, afterSeconds: 1.5);
        var arrivesAt = match.Now + TimeSpan.FromSeconds(2.8);

        var events = match.Wait(2.9);

        Assert.Single(events.OfType<PartyArrived>());
        Assert.All(Everyone, id =>
        {
            var you = You(match, id);
            Assert.Equal("enter", you.Beat!.Kind);
            Assert.Equal(arrivesAt.ToUnixTimeMilliseconds(), you.Beat.StartedAtMs);
            Assert.Equal(arrivesAt.ToUnixTimeMilliseconds() + 4300, you.Beat.EndsAtMs);
            Assert.NotNull(you.Question); // on its way: it comes up as the arrival ends
            Assert.True(you.Regroup!.Arrived);
        });
        Assert.True(match.Engine.Dungeon!.ClockStopped); // the arrival is held time, like the opening
        Assert.Empty(match.Press("A2", 0, afterSeconds: 1)); // and the buttons wait for it

        match.Wait(3.3);

        Assert.All(Everyone, id => Assert.False(match.AdventurerOf(id).IsAway));
        Assert.False(match.Engine.Dungeon.ClockStopped);
        Assert.Equal("enter", You(match, "A2").Beat!.Kind); // the last beat until they answer: the arrival, over
    }

    [Fact]
    public void Nobody_earning_a_reward_means_nobody_waits()
    {
        var match = Party();
        match.Press("A1", 1, afterSeconds: 4); // Ann misses: 3 of 4 is under 80%

        var events = AnnClearsFloorOne(match);

        Assert.Empty(events.OfType<RewardOffered>());
        Assert.All(Everyone, id => Assert.Null(match.AdventurerOf(id).Regroup));
        Assert.Contains(match.Press("A2", 0, afterSeconds: 1), e => e is MonsterHit); // Bob's straight into floor 2
    }

    [Fact]
    public void A_solo_player_has_nobody_to_wait_for()
    {
        var settings = new MatchSettings { Format = GameFormat.Dungeon, MatchSeconds = 300, Dungeon = { BossChargeSteps = 0 } };
        var match = new TestMatch(GameModeKind.FreeForAll, settings, stations: ["A1"], dungeon: Map, rewards: true);
        match.StartPlaying();
        AnnClearsFloorOne(match);

        match.Press("A1", 0, afterSeconds: 1.5);

        Assert.Null(match.AdventurerOf("A1").Regroup);
        Assert.False(match.AdventurerOf("A1").IsAway);
        Assert.Equal(match.Now + TimeSpan.FromSeconds(2.8), match.StreamOf("A1").CurrentShownAt); // the question's back after the pick's moment
    }

    // ---------------------------------------------------------------- After a mini game

    /// <summary>Floor 1: a rat, the rune lock (6 on the mark in a row, 30 s; a 3.5 s intro, a 3.2 s result), another rat, a boss.</summary>
    private static readonly DungeonMap LockMap = new(
        [new DepthDef("d", "Depth", [
            new FloorDef(Rooms: [["rat"], ["rat"], ["boss"]], Minigame: MinigameKind.RuneLock, MinigameAfterRoom: 1),
            new FloorDef(["rat"])])],
        [
            new MonsterDef("rat", "Rat", "rat", Hp: 20, Damage: 10, AttackSeconds: 10),
            new MonsterDef("boss", "Boss", "goblin-boss", Hp: 1000, Damage: 10, AttackSeconds: 10, IsBoss: true),
        ]);

    private static readonly string[] AnnAndBob = ["A1", "A2"];

    /// <summary>Ann and Bob kill the first rat: they're both at the rune lock, its intro over.</summary>
    private static TestMatch AtTheLock(bool rewards = false)
    {
        var match = Party(map: LockMap, rewards: rewards, stations: AnnAndBob);
        match.Press("A1", 0, afterSeconds: 4);
        match.Wait(3.5);
        return match;
    }

    /// <summary>They stop the needle on the mark six times running: they've won it.</summary>
    private static void OpensTheLock(TestMatch match, string stationId = "A1")
    {
        for (var hit = 0; hit < 6; hit++)
        {
            var game = (RuneLock)match.AdventurerOf(stationId).Minigame!;
            var needle = game.NeedleAt(match.Now);
            var ahead = game.DegreesPerSecond > 0 ? game.MarkAngle - needle : needle - game.MarkAngle;
            match.Press(stationId, 0, afterSeconds: (((ahead % 360) + 360) % 360) / Math.Abs(game.DegreesPerSecond));
        }
        Assert.True(match.AdventurerOf(stationId).Minigame!.Won);
    }

    /// <summary>Waits a second at a time until <paramref name="done"/> (at most a minute); returns every event on the way.</summary>
    private static List<MatchEvent> WaitUntil(TestMatch match, Func<bool> done)
    {
        var events = new List<MatchEvent>();
        for (var second = 0; second < 60 && !done(); second++)
            events.AddRange(match.Wait(1));
        Assert.True(done());
        return events;
    }

    [Fact]
    public void After_a_mini_game_whoever_is_done_waits_and_the_party_faces_the_next_monster_together()
    {
        var match = AtTheLock();
        OpensTheLock(match);
        WaitUntil(match, () => match.AdventurerOf("A1").Minigame == null); // her win's result has shown

        var ann = match.AdventurerOf("A1");
        Assert.True(ann.IsWaitingForParty);
        Assert.Null(ann.AttackAt);
        var you = You(match, "A1");
        Assert.Null(you.Question);
        Assert.Equal("Minigame", you.Regroup!.After);
        Assert.Equal("RuneLock", you.Regroup.Party[1].Playing); // Bob's still at it
        Assert.Empty(match.Press("A1", 0, afterSeconds: 1));

        var events = WaitUntil(match, () => match.AdventurerOf("A2").Minigame == null); // his time runs out, then his result

        var arrived = Assert.Single(events.OfType<PartyArrived>());
        Assert.Equal(RegroupAfter.Minigame, arrived.After);
        Assert.All(AnnAndBob, id =>
        {
            Assert.False(match.AdventurerOf(id).IsAway);
            Assert.NotNull(match.AdventurerOf(id).AttackAt);
            Assert.NotNull(You(match, id).Question);
        });
        Assert.Equal(match.StreamOf("A1").CurrentShownAt, match.StreamOf("A2").CurrentShownAt); // the next monster, at the same moment
        Assert.Equal("Rat", match.DelveOf("A1").Encounter.Monster.Name);
        Assert.Contains(match.Press("A1", 0, afterSeconds: 1), e => e is MonsterHit);
    }

    [Fact]
    public void Mini_game_prizes_are_picked_while_the_others_wait_then_the_party_goes_on_together()
    {
        var match = AtTheLock(rewards: true);
        OpensTheLock(match, "A1");
        OpensTheLock(match, "A2");
        WaitUntil(match, () => match.AdventurerOf("A1").IsChoosing && match.AdventurerOf("A2").IsChoosing); // their prizes: the cards
        match.Press("A2", 0, afterSeconds: 1); // Bob picks first, and waits for Ann

        Assert.True(match.AdventurerOf("A2").IsWaitingForParty);
        Assert.True(You(match, "A2").Regroup!.Party[0].Choosing);
        Assert.Empty(match.Wait(3).OfType<PartyArrived>());
        match.Press("A1", 0, afterSeconds: 0);
        var pickedAt = match.Now;
        Assert.True(match.AdventurerOf("A1").IsWaitingForParty); // picked: she waits too, for her pick's moment

        var events = match.Wait(2.9);

        Assert.Single(events.OfType<PartyArrived>());
        Assert.All(AnnAndBob, id => Assert.Equal(pickedAt + TimeSpan.FromSeconds(2.8), match.StreamOf(id).CurrentShownAt));
        Assert.All(AnnAndBob, id => Assert.False(match.AdventurerOf(id).IsAway));
    }

    // ---------------------------------------------------------------- After the room behind a fork's door

    /// <summary>Ann and Bob kill the rat before the boss, vote door A (High Stakes) and go through it: the room's intro is on.</summary>
    private static TestMatch InTheRoom(bool rewards = false, bool battleBeats = false)
    {
        var match = Party(map: ForkTests.MapWith(MinigameKind.HighStakes), rewards: rewards, battleBeats: battleBeats, stations: AnnAndBob);
        match.Press("A1", 0, afterSeconds: 4);                       // the rat dies: the fork (after the kill beat, with beats on)
        match.Press("A1", 0, afterSeconds: battleBeats ? 3.1 : 1.1); // door A...
        match.Press("A2", 0, afterSeconds: 0);                       // ...both of them: decided
        match.Wait(2.1);                                             // it opens: High Stakes
        Assert.All(AnnAndBob, id => Assert.IsType<HighStakesRoom>(match.AdventurerOf(id).Minigame));
        return match;
    }

    [Fact]
    public void After_a_fork_s_room_whoever_is_done_waits_and_the_boss_comes_in_on_every_screen_at_once()
    {
        var match = InTheRoom(battleBeats: true);
        match.Press("A1", 3, afterSeconds: 3.6); // Ann passes on the bet
        WaitUntil(match, () => match.AdventurerOf("A1").Minigame == null);

        Assert.True(match.AdventurerOf("A1").IsWaitingForParty);
        Assert.Null(match.AdventurerOf("A1").BossEntranceAt); // the boss hasn't come in for her alone
        Assert.Equal("ForkRoom", You(match, "A1").Regroup!.After);

        var events = WaitUntil(match, () => match.AdventurerOf("A2").Minigame == null); // Bob's time to choose runs out: a pass

        Assert.Equal(AnnAndBob, events.OfType<BossEntered>().Select(e => e.OwnerId).Order());
        var ann = You(match, "A1");
        var bob = You(match, "A2");
        Assert.Equal(("boss", true), (ann.Beat!.Kind, ann.Beat.Entrance));
        Assert.Equal((ann.Beat.StartedAtMs, ann.Beat.EndsAtMs), (bob.Beat!.StartedAtMs, bob.Beat.EndsAtMs));
        Assert.Equal(match.StreamOf("A1").CurrentShownAt, match.StreamOf("A2").CurrentShownAt); // then the boss's questions, together
        Assert.Equal("Boss", match.DelveOf("A1").Encounter.Monster.Name);
    }

    [Fact]
    public void A_reward_won_in_a_fork_s_room_is_picked_before_the_party_watches_the_boss_come_in()
    {
        var match = InTheRoom(rewards: true);
        match.Press("A1", 0, afterSeconds: 3.6); // Ann bets...
        match.Press("A1", 0, afterSeconds: 1.1); // ...and wins (a hard one from the stream: its right answer is A)
        match.Press("A2", 3, afterSeconds: 0);   // Bob passes
        WaitUntil(match, () => match.AdventurerOf("A1").IsChoosing);

        Assert.Null(match.AdventurerOf("A1").BossEntranceAt); // the cards come first, the boss after
        WaitUntil(match, () => match.AdventurerOf("A2").IsWaitingForParty);
        match.Press("A1", 0, afterSeconds: 1);
        var pickedAt = match.Now;

        var events = match.Wait(2.9);

        Assert.Equal(AnnAndBob, events.OfType<BossEntered>().Select(e => e.OwnerId).Order());
        Assert.All(AnnAndBob, id => Assert.Equal(pickedAt + TimeSpan.FromSeconds(2.8), match.StreamOf(id).CurrentShownAt));
    }

    // ---------------------------------------------------------------- Q.U.E.R.I.E. on the waiting screen

    /// <summary>One line per moment, "Moment: {name}", so a test can tell which he picked and who it names.</summary>
    private static readonly QuerieLines Lines = new(Enum.GetValues<QuerieMoment>()
        .ToDictionary(m => m, m => (IReadOnlyList<QuerieLine>)[new QuerieLine($"{m}: {{name}}")]));

    /// <summary>His remarks to <paramref name="ownerId"/> about who they're waiting for, among <paramref name="events"/>.</summary>
    private static List<string> WaitRemarksTo(IEnumerable<MatchEvent> events, string ownerId) =>
        events.OfType<QuerieSpoke>().Select(e => e.Quip)
            .Where(q => q.AboutOwnerId == ownerId && q.Moment is QuerieMoment.WaitingOnPick or QuerieMoment.WaitingOnPlay)
            .Select(q => q.Text).ToList();

    [Fact]
    public void While_they_wait_Querie_needles_them_about_who_they_are_waiting_for()
    {
        var match = Party(querie: Lines);
        AnnAndCatClearFloorOne(match); // Ann and Cat pick their rewards; Bob waits

        Assert.Empty(WaitRemarksTo(match.Wait(1), "A2")); // a wait that's over this soon gets nothing
        Assert.Equal(["WaitingOnPick: Ann and Cat"], WaitRemarksTo(match.Wait(0.6), "A2"));
        Assert.Equal("WaitingOnPick", You(match, "A2").Quip!.Moment); // on his screen
        Assert.Empty(WaitRemarksTo(match.Wait(3), "A2"));             // not again straight away...
        match.Press("A1", 0, afterSeconds: 0);                        // (Ann picks; Cat's still at it)
        Assert.Equal(["WaitingOnPick: Cat"], WaitRemarksTo(match.Wait(5), "A2")); // ...but every 8 s while it lasts
    }

    [Fact]
    public void Waiting_on_a_teammate_s_mini_game_he_names_who_is_still_playing()
    {
        var match = Party(map: LockMap, rewards: false, stations: AnnAndBob, querie: Lines);
        match.Press("A1", 0, afterSeconds: 4); // the rat: the rune lock
        match.Wait(3.5);
        OpensTheLock(match);

        var events = new List<MatchEvent>();
        for (var i = 0; i < 30 && WaitRemarksTo(events, "A1").Count == 0; i++)
            events.AddRange(match.Wait(0.5));

        Assert.Equal(["WaitingOnPlay: Bob"], WaitRemarksTo(events, "A1"));
        Assert.True(match.AdventurerOf("A1").IsWaitingForParty);
    }

    [Fact]
    public void Without_his_lines_the_wait_is_quiet()
    {
        var match = Party();
        AnnClearsFloorOne(match);

        Assert.Empty(match.Wait(10).OfType<QuerieSpoke>());
    }
}
