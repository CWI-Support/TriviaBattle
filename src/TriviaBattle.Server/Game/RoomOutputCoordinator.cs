using TriviaBattle.Core.Input;
using TriviaBattle.Core.Matches;
using TriviaBattle.Core.Output;
using TriviaBattle.Core.Stations;

namespace TriviaBattle.Server.Game;

/// <summary>
/// Decides what the button LEDs and room lights should do for the current match state, and
/// tells every <see cref="IRoomOutput"/> (console in dev, the PLC in the venue).
///
/// LED rules for each seated station's four answer buttons:
/// <list type="bullet">
///   <item>Playing: all four on ("press now"), except off during a wrong-answer lockout
///         (for the whole team in 2v2 Group) and, in Dungeon format, while a battle beat plays (presses
///         don't count until the next question is up; QuestionShown brings them back on), or while they wait for
///         teammates to finish their mini game or pick their rewards (a regroup).</item>
///   <item>Results: the winners' buttons blink.</item>
///   <item>Anything else, or match over: off.</item>
/// </list>
/// The action button (the fifth) lights whenever pressing it would do something: while Playing, when
/// they hold a power-up and aren't downed.
/// Several groups can play in one room at once. LEDs belong to each station's own match; the
/// room's lighting cue follows the busiest match in the room: Playing (Boss while anyone faces a boss),
/// then Results, then Intro, else Idle.
/// </summary>
public class RoomOutputCoordinator(
    IEnumerable<IRoomOutput> outputs,
    ButtonMap buttonMap,
    StationLayout stations,
    TimeProvider? clock = null) : IMatchBroadcaster
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public void MatchChanged(MatchEngine match, IReadOnlyList<MatchEvent> events, IReadOnlyList<MatchEngine> runningMatches)
    {
        if (events.All(e => e is LeaderboardPlacement))
            return; // a new high score doesn't change the lights

        var finished = events.Any(e => e is MatchFinished);
        var leds = new Dictionary<int, LedState>();

        foreach (var player in match.Roster.Players)
        {
            for (var answer = 0; answer < 4; answer++)
            {
                if (buttonMap.FindButtonId(player.StationId, answer) is int buttonId)
                    leds[buttonId] = finished ? LedState.Off : LedFor(match, player, _clock.GetUtcNow());
            }
            if (buttonMap.FindButtonId(player.StationId, ButtonPress.Action) is int actionId)
                leds[actionId] = finished ? LedState.Off : ActionLedFor(match, player);
        }

        var roomIds = match.Roster.Players.Select(p => stations.Find(p.StationId)!.RoomId).Distinct().ToList();

        foreach (var output in outputs)
        {
            output.SetButtonLeds(leds);
            foreach (var roomId in roomIds)
                output.SetLightingCue(roomId, RoomCue(roomId, runningMatches));
        }
    }

    /// <summary>The cue for the busiest match still running in the room (Idle if there are none).</summary>
    private LightingCue RoomCue(string roomId, IReadOnlyList<MatchEngine> runningMatches)
    {
        var inRoom = runningMatches
            .Where(m => !m.IsFinished && m.Roster.Players.Any(p => stations.Find(p.StationId)?.RoomId == roomId))
            .ToList();
        var phases = inRoom.Select(m => m.Phase).ToList();

        // A side whose time is up is done with its boss (a race, a battle): only the ones still playing count.
        var bossFight = inRoom.Any(m => m.Phase == MatchPhase.Playing
            && m.Dungeon?.Delves.Any(d => !m.Dungeon.IsDone(d.PartyId) && d.Encounter.Monster.IsBoss) == true);
        if (bossFight) return LightingCue.Boss;
        if (phases.Contains(MatchPhase.Playing) || phases.Contains(MatchPhase.Continue)) return LightingCue.Question; // "Continue?" is still the game
        if (phases.Contains(MatchPhase.Results)) return LightingCue.Results;
        if (phases.Contains(MatchPhase.Intro)) return LightingCue.Intro;
        return LightingCue.Idle;
    }

    /// <summary>
    /// On while they could use a power-up (PowerUpFound / PowerUpUsed events bring fresh updates), or while their mini
    /// game uses it (the chest shuffle's fifth chest, the ring puzzle's next ring). Off once their side's done, and while
    /// they pick a floor reward.
    /// </summary>
    private static LedState ActionLedFor(MatchEngine match, Player player)
    {
        var ownerId = match.Mode.GetAnswerOwnerId(player);
        var adventurer = match.Dungeon?.FindAdventurer(ownerId);
        if (match.Phase != MatchPhase.Playing || adventurer == null || match.ClockOf(ownerId) is { IsDone: true })
            return LedState.Off;
        if (adventurer.Fork != null)
            return LedState.Off; // at a fork before a boss: only A and B (the doors) do anything
        if (adventurer.IsWaitingForParty)
            return LedState.Off; // waiting for teammates to finish (a regroup): nothing to press
        if (adventurer.IsChoosing)
            return LedState.Off; // picking a floor reward: the answer buttons pick, the power-up waits for the fight
        if (adventurer.Minigame is { } game)
            return game.UsesActionButton && game.FinishedAt == null ? LedState.On : LedState.Off;
        return adventurer is { Held: not null, IsDowned: false } ? LedState.On : LedState.Off;
    }

    private static LedState LedFor(MatchEngine match, Player player, DateTimeOffset now)
    {
        switch (match.Phase)
        {
            case MatchPhase.Playing:
                // LockoutEnded and QuestionShown (from the engine's tick) bring fresh updates when they end.
                var stream = match.StreamFor(player);
                if (match.ClockOf(stream.OwnerId) is { IsDone: true })
                    return LedState.Off; // their side's time is up (a race, a battle): the buttons do nothing now
                if (match.Dungeon?.FindAdventurer(stream.OwnerId) is { IsWaitingForParty: true })
                    return LedState.Off; // waiting for teammates to finish (a regroup; PartyArrived, QuestionShown bring them back)
                var beatPlaying = stream.CurrentShownAt > now;
                return stream.LockedOutUntil == null && !beatPlaying ? LedState.On : LedState.Off;

            case MatchPhase.Results:
                var standingId = match.Mode.UsesTeams ? player.TeamId : player.StationId;
                var isWinner = match.GetStandings().Any(s => s.Rank == 1 && s.Id == standingId);
                return isWinner ? LedState.Blink : LedState.Off;

            default:
                return LedState.Off;
        }
    }
}
