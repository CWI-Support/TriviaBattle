# Architecture

## The big idea

**One server owns all game state. Every screen is a thin browser window that shows what the
server tells it and sends back what the user did.** No game rules live in the browser.

```
  physical buttons ──► PLC ──Modbus──┐
                                     ▼
  keyboard (dev) ──────────────► IButtonInput          (input layer: knows raw button ids)
                                     │ ButtonEvent {buttonId 10-29, sequence, time}
                                     ▼
                               ButtonRouter ──uses──► ButtonMap (config/buttons.json)
                                     │ ButtonPress {stationId, answerIndex, sequence, time}
                                     ▼
  kiosk ──HTTP (start match)──► MatchHost ──────────► MatchEngine (one per match)
  admin ──HTTP──────────────►   (one lock)               uses IGameMode + MatchSettings
                                     │ MatchEvents
                                     ▼
                              IMatchBroadcaster(s) ──SignalR snapshots──► main / player / kiosk screens
                                                   ──(Phase 4)──────────► button LEDs, room lights
```

Screens can all run on one PC (several Chromium kiosk windows on several outputs) or on separate
machines on the LAN. A screen knows what it is from its URL (`/display/main`, `/display/player/2`,
`/kiosk`, `/admin`), so the deployment doesn't matter to the code.

## Words used in the code

| Term | Meaning |
|---|---|
| **Room** | A physical space with stations, e.g. room `A`. |
| **Station** | One player position: a screen plus 4 answer buttons and an action button. Id = room + number, e.g. `A1`. |
| **Match** | One game, played by a *set of stations*. A match isn't tied to a room, so two rooms can later be linked into one 8-station match. |
| **Seat** | A player sitting at a station for a match. |
| **Answer owner** | Who an answer counts for: the station (individual modes) or the team (2v2 Group). |
| **Question stream** | One answer owner's own run of questions while the clock runs (`QuestionStream`). Answering moves straight on to the next one. |
| **Phase** | Where the match is: Intro, Playing, Results, Finished. |
| **Snapshot** | The full state of a match as one particular screen is allowed to see it. |

## The match engine

`Core/Matches/MatchEngine.cs` is a plain state machine. Three things drive it:

- `Tick(now)`: called 20x/second by `MatchTicker`. It ends wrong-answer lockouts that have run out, and moves to the next phase when the current one's time is up.
- `HandlePress(press, now)`: a button press from one of this match's stations.
- `Abort(now)`: operator stop.

Each call returns the `MatchEvent`s that happened. The engine never reads the clock itself and
has no threads or locks, so tests can play a whole match in microseconds with a fake time.
`MatchHost` holds the only lock, so presses, ticks and admin actions never overlap.

Phase flow:

```
Intro → Playing (the clock runs for Game:MatchSeconds) → Results → Finished
           ↑   ↓
         Continue?   Dungeon games: the clock ran out; a swipe (a second paid session) goes back to Playing
```

Every match is a **timed rapid-fire round**: answer as many questions as you can before the clock
runs out. While Playing, each answer owner has its own `QuestionStream`:

- A press answers that owner's current question, scores it, and shows the next question at once.
- Each stream gets its own shuffled order of the whole category (chosen difficulty first), so
  neighbours can't read ahead on each other's screens. A stream that runs out starts again.
- A press within `Game:NewQuestionGraceSeconds` of a new question appearing is ignored, so one press
  (or two 2v2 Group teammates pressing together) can't also answer the next, unseen question.
- Right: `Game:CorrectPoints`. Wrong: depends on `WrongAnswerPenalty`. `Lockout` freezes that
  owner's buttons for `LockoutSeconds` (the engine raises `LockoutEnded` when it runs out);
  `LosePoints` takes off `WrongAnswerPoints`, so scores can go below zero.

The round length and the penalty are game rules the operator sets on the Operator screen (`/operator`, the admin page's first tab).
`GameRulesService` saves them in the `AppSettings` table and lays them over `"Game"` from
appsettings.json when a match starts.

### Fair timing

Every press carries a `Sequence` (press order) and a `PressedAt` time from the input layer. With
the PLC, sequence comes from the PLC's own latch order. Who pressed first is therefore decided by
the hardware, not by network or polling delays. Response time is `PressedAt - question shown`;
total time on correct answers breaks score ties.

## Game modes

Game modes are small strategy classes (`IGameMode` in `Core/Modes`: `FreeForAllMode`,
`TeamSharedAnswerMode`, `TeamCombinedScoreMode`), chosen at the kiosk for each match, so a new
mode doesn't touch the engine. A game mode answers three questions:
1. Does it use teams?
2. Who owns a player's answers (`GetAnswerOwnerId`)? That's also whose question stream they play:
   their own, or their team's shared one in 2v2 Group.
3. Who gets the points (or penalty) for an answer (`ScoreAnswer`)?

### Dungeon format (Dungeon Quiz Quest)

`MatchSettings.Format` picks the game: `Classic` (the rapid-fire quiz) or `Dungeon`. A mode (who
owns answers, who scores) is independent of the format, so every mode works in both.

In Dungeon format the engine has a `DungeonRun` (`Core/Dungeon`), which holds the combat rules;
`MatchEngine` runs the match as usual (phases, question streams, scoring) and hands it every answer and
tick. The run is built around parties, so solo and group play share one set of rules:
- A **party** is a team, or a player on their own (a solo game is a party of one). Each party has one
  `Delve`: its floor, its room and the monsters in it (`Delve.Foes`, each a `Foe` with its own HP and poison).
  A room holds one monster or a pack (`FloorDef.Rooms` in `config/dungeon.json`); the party fights the one in
  front (`Delve.Encounter`), whose hourglass and attacks count, and the others wait their turn. When the one in
  front dies the next in the room steps up; an empty room leads to the next. Parties race each other down.
- Each answer owner is an **`Adventurer`** with their own HP, streak, hourglass and hero class. Every
  adventurer in a party hits the same monster. In 2v2 Group teammates share their question, so the team is one
  adventurer (fighting as the first teammate's hero); in 2v2 Combined each teammate is an adventurer on the
  team's delve.

The rules:
- A correct answer is `DungeonRun.Strike`: `HitDamage` (the same for every question, whatever its difficulty: a
  bigger number the screen couldn't explain only confused players) and a crit if fast (within
  `CritWithinSeconds`, a set 3 seconds), taken off the monster in front. The answer's points are what it did
  (`DealtHit.TotalDamage` plus any HP healed), so scores, results and leaderboards work unchanged.
- **Class stats** (`ClassStats`, one per class in `ClassSettings`, `StatsFor`): `Hp` (of `AdventurerHp`), `DamageDealt` (of a right
  answer's damage, before crits and combos; a Wizard's splash follows it) and `DamageTaken` (of a monster's hit), all shares
  where 1 is normal. Every class is tuned the same way; floor rewards (below) raise them. Monsters
  hit harder on each loop through the dungeon (`LoopDamageBonus`, beside `LoopHpBonus`): an `Encounter` carries its
  `MaxHp` and `Damage` for its floor.
- **Hero classes** (`HeroClass`, numbers in `ClassSettings`, all in `DungeonRun`): the Rogue's crits use
  `RogueCritMultiplier`; the Tank's fast window is `TankFastSeconds` and it takes `Tank.DamageTaken` of a hit; the
  Healer's fast answer heals the standing party member lowest on HP (`DealtHit.HealedOwnerId`), or with nobody hurt
  adds a poison stack to the monster in front (`Delve.Poison`; `DungeonRun.TickPoison` does its damage every
  tick, raising `MonsterPoisoned`, and a poison kill is a kill but scores nothing: `DungeonRun.PartyKilled` gives the party its kill
  beat, as for a teammate's kill (`Adventurer.WatchedKill`; the snapshot's `BeatView.ByPoison`, with the killing `BeatView.Hit`),
  and their question comes back after it). The poison waits while play does: with the whole party away (a mini game, a
  reward pick: `Delve.HoldPoison`), and after a continue (`DungeonRun.ResumePoison`), so no burst of missed bites lands at
  once; the Wizard's fast answer splashes
  every other monster in the room (`DealtHit.Splashes`); the Pugilist is the only class with a combo
  (`DealtHit.Combo`, `ComboCount`); the Warlock's patron decides once per question (`PlanReveal`, when the hourglass
  turns over) whether to show the answer when the hourglass is down to `WarlockRevealSecondsLeft`
  (`DungeonRun.RevealsDue`, raising `PatronRevealed`; the snapshot sends `QuestionView.Revealed` to that screen
  only), and any answer after `WarlockSlowSeconds` costs `WarlockSlowDamage` HP (`PatronPrice`, never downing
  them); the Ranger's screen gets `QuestionView.PeekFromMs`, `RangerPeekSeconds` before the beat ends (only what
  it shows changes: presses before the question is up are ignored as always). A hero's key is its class name
  (`Heroes.ClassOf`); a kiosk game plays the default, the Tank.
- A wrong answer, or the adventurer's hourglass running out (`Tick`), is `DungeonRun.TakeHit`. A timeout
  is recorded as a `GivenAnswer` with `TimedOut` (no press) and the question moves on.
- At 0 HP an adventurer is downed: their stream is locked out, then they get up at full HP. On their own
  that's `DownedSeconds`. In a party of two or more they wait for their teammates: `ReviveAnswers` right
  answers from them (counted on whoever has been down longest) revive them at once, with
  `PartyDownedSeconds` as the safety net. When the whole party is down, the monster heals to full and
  everyone gets up after `DownedSeconds`.
- **Lives** (`DungeonSettings.Lives`, 3; 0 = no limit): each downing costs one (`Adventurer.Lives`). Downed on the last,
  `Adventurer.IsOut`: `DownedUntil` is `DateTimeOffset.MaxValue` (their buttons dead for good), `GetUp` does nothing, and
  revives, Potions, the whole-party-down get-up, mini games and rewards all pass them by; `TakenHit.Out` marks that hit.
  In a party they still see a teammate's question (`YouView.Helping`). When `DungeonRun.EveryoneOut`, `MatchEngine.Tick`
  ends Playing whatever the clock says ("Continue?"), and `Continue` calls `DungeonRun.RestoreLives` (lives back, the out
  back up, their lockout ended). Snapshots: `DelveView.Lives`/`MaxLives`/`Out`, `PartyMemberView.Lives`/`Out`.
- **Party combo:** when every other standing member of the party has answered right within
  `PartyComboSeconds`, the hit that completes it does `PartyComboBonus` more damage
  (`DealtHit.PartyCombo`). Then everyone needs a fresh right answer for the next one.
- The hourglass only runs while their buttons work: it stops during a lockout and restarts after. Its last
  `HourglassCountdownSeconds` (3) are a countdown: `Tick` raises `HourglassCountdown` for each whole second
  (`Adventurer.CountDown`, once each per hourglass), the room ticks, and the station winds up from
  `DelveView.CountdownFromMs` (the sand red, the glass shaking, red edges, the 3D monster rearing into its attack).
- **The clock.** Every Dungeon game, solo or group, runs on an arcade clock, one per match: a paid session
  starts at `ClockStartSeconds` and every kill adds time (`DungeonRun.SecondsEarnedBy`: `SecondsPerKill`, or
  `SecondsPerBoss` for a boss; a Wizard's splash kills count), so the better they play, the longer they play.
  `MatchEngine` moves `PhaseEndsAt` back, with no cap: a session lasts until the clock runs out. Time per kill
  is scaled for a party: it faces monsters with `PartyHpPerMember` more HP per extra member
  (`DungeonRun.HpScaleFor`, applied by `Delve`), so its kills earn `HpScaleFor(n) / n` of the time. A match with
  several sides (a race: each player; a team battle: each team) runs a clock per side instead (`PartyClock`,
  `MatchEngine.PartyClocks`, made when Playing starts): a side's kills and Time rewards add to its own clock and its
  mini games and reward picks hold only its own; a side whose time runs out, or that's all out of lives, is done
  (`SideFinished`, `DungeonRun.EndParty`: its hourglasses stop, its presses are ignored), with no continue; Playing ends
  when the last side is done, and `PhaseEndsAt` follows the last side still playing; a press after its own side's time
  ran out counts for nothing even before the tick that finishes it, and a finished side's clock stands still where it was
  (`PartyClock.Finish`). Each station's snapshot carries its own side's clock in the match-clock fields, and each lane's
  `DelveView.ClockEndsAtMs`/`TimeUp` (the main screen's lanes); room screens get the last side's, held time and all
  (`MatchEngine.ShowLastSideClock`), and pop no "+10s" on the big clock (each lane has its own).
  The defaults aim at 3-4
  minutes for an average player, about two bosses; `DungeonPacingTests` plays simulated games on the shipped
  `config/dungeon.json` to keep it there (run it after changing the content or the clock). `MatchEngine.RoundSeconds`
  is the starting length, `EarnsTime` says it's the arcade clock (Classic plays a fixed `MatchSeconds`); the
  snapshot carries both (`MatchSeconds`, `EarnsTime`), and screens pop "+10s" when the end time moves.
- **Continue?** When the clock runs out, the match goes to `MatchPhase.Continue` for `ContinueCountdownSeconds`
  instead of Results. `MatchEngine.Continue(now)` (a card swipe at any station in the match: a second paid
  session) goes back to Playing for everyone on a fresh `ContinueSeconds` clock, same floor, same HP, the same
  question shown again; no swipe and the countdown runs into Results. Each continue is a session of its own, so
  there's no limit on how many. On the station, the clock running out is a moment of its own: TIME'S UP! (WIPED OUT! with
  everyone out of lives) covers the screen for 2.4 s as Continue? or the results come up (`UI.showEndMoment`, in its
  own layer outside the fitted body), and a Dungeon game's results are the run's card: the hero, the floor reached,
  monsters slain, right answers, mini games won and score (`DungeonView.runCard`, rising in as the moment lifts:
  `UI.afterEndMoment`). The main screen does the same for a game shown on its own, with a card per side in their
  places, the winner's glowing (`main-screen.js` and `player-screen.js`, `dungeonResults`, share both helpers). `MatchHost.ContinueAtStation` is what the station
  card readers call (`POST /api/stations/{id}/swipe`), as does `POST /api/dev/continue/{stationId}` (the dev buttons
  page) and the Operator screen's "Give a continue" (`POST /api/matches/{id}/continue`). The clock and continue
  numbers are Operator-screen rules (`GameRulesService`).
- **Floors made up per match** (`DungeonPlan`). `config/dungeon.json` is loaded as a plan; a floor written with
  `RoomCount`, `RoomHp`, `Pool` and `Boss` is laid out fresh for each match by `DungeonPlan.Build` (`MatchHost`
  calls it per match, so every party in a match fights the same rooms): `RoomCount` rooms, each filled at random
  from the pool to about `RoomHp` (a monster that would take the room more than a quarter over isn't picked, up to
  `MaxPack` monsters), then the boss's room. The result is a plain `DungeonMap`; floors written out room by room
  still work.
- **Bosses.** A made-up floor ends in its boss's room. The kill that empties the room before it is marked
  `DealtHit.BossAhead`: the beat is `boss` (the boss's entrance, `BossBeatSeconds`: WARNING!, then in 3D it leaps into
  the room, see Graphics), the room hears the boss
  sound and the main screen shows its banner. (A floor cleared, `FloorCleared`, is the boss's own death, which leads
  to the next floor.) Against a boss each adventurer's questions go round a **charge cycle** of `BossChargeSteps`
  (`Adventurer.ChargeAgainst` / `ChargeUp`, per adventurer, since each has their own questions): its hits build from
  `BossWeakHit` to normal (`DungeonSettings.BossHitAt`), and on the last step, full charge, a miss or a timeout takes
  `BossChargedHit` of its damage (`TakenHit.Charged`) while a right answer staggers it for `StaggerBonus` more
  (`DealtHit.Staggered`). Any answer then starts the cycle over. The snapshot carries the step for the question now
  (`DelveView.BossCharge`, of `BossChargeSteps`; 0 steps = not fighting a boss) so the screens can warn of the blow.
- **Floor rewards** (`Reward`, numbers in `RewardSettings`, `"Game:Dungeon:Rewards"`). Every answer counts towards the
  adventurer's `FloorTrial` for the floor they're on (`Adventurer.CountAnswer`, from `Strike` and `TakeHit`: timeouts
  count as misses). When a floor clears (`DealtHit.FloorCleared`, from an answer or the Healer's poison),
  `MatchEngine` calls `DungeonRun.OpenRewards`: each party member at or over `Accuracy` gets a `RewardOffer` of
  `Choices` random rewards (`RewardOffered`), opening when the boss's death beat ends. While `Adventurer.IsChoosing`
  their hourglass is stopped (`StartHourglass` won't run it), the snapshot has no question but `YouView.Reward`, and
  `HandlePress` sends answer buttons to `ChooseReward` (after `PickDelaySeconds`; the action button picks nothing and its LED is
  off: a power-up waits for the fight); at `EndsAt` the tick picks one at
  random. A pick (`RewardChosen`) goes on `Adventurer.Rewards`, and the question comes back after a `reward` beat
  (`RewardSettings.BeatSeconds`: the same cards, from `RewardTaken.Offer`, the one picked lighting up as the others fall
  away, then the reward big). The arcade clock stands still while they choose (see Mini games: `IsAway`, `HoldTheClock`).
  Rewards are read live where the numbers are used (`DamageShare`, `DamageTakenShare`, `FastSecondsOf`, and each class
  power's `...Of`); only Vitality (max HP) and Last Stand (a count, used in `Adventurer.TakeHit`) change state.
  `RewardAmount` is the number each card shows. Screens: `js/dungeon-rewards.js`, `css/dungeon-rewards.css`.
  **A party goes on together** (`Regroup`, `RegroupAfter`): whenever a party of two or more goes its own ways for a
  while, `StartRegroup` puts the ones going in one `Regroup` (`Adventurer.Regroup`, part of `IsAway`, so
  hourglasses stop and the clock holds): `OpenRewards` (`FloorRewards`: the whole party but anyone out of lives or
  already away), `StartMinigames` (`Minigame`: everyone playing) and `ForksDue` (`ForkRoom`: everyone going through
  the door). Whoever's done with their part (`IsWaitingForParty`: no mini game left, no reward to pick) waits:
  `HandlePress` ignores their buttons and their LEDs are off. `DoneInRegroup` (from `MinigamesDue` as a go ends, a
  winner once they've picked, and from `ChooseReward`) sets `Regroup.ArrivesAt` when the last is done (after a pick,
  that pick's `BeatSeconds` on). The tick's `DungeonRun.RegroupsDue` (after `MinigamesDue`) then sends them on, every
  screen at once (`PartyArrived`): after a floor's rewards the arrival on the next floor (`Adventurer.ArrivedAt`, every
  stream started at `Regroup.EndsAt`, `OpeningBeatSeconds` later: beat `enter`, the opening's drawing), after a fork's
  room the boss's entrance (`BossEnters` for each, `BossEntered`), after a mini game straight to the next monster; once
  that's over they all leave it with fresh hourglasses at the same moment. The snapshot sends `YouView.Regroup` (what it's
  after, who's still playing or choosing and until when, what each took, `ArrivesAtMs`) and the question once the arrival
  has begun. The station draws the waiting screen (`DungeonRewards.waiting`); after a floor's rewards it goes dark as the
  arrival begins. A solo player never regroups: they go on when they're done, as before.
- **Mini games** (`Core/Dungeon/Minigames`, numbers in `MinigameSettings`, `"Game:Dungeon:Minigames"`). `DungeonMap.MinigameOn`
  rolls every floor reached for one by `MinigameChance` (config/dungeon.json), loops included (a loop repeats a floor's
  rooms, not its mini game): its own `Random` from the match's seed and the floor number, so every party meets the same
  ones; after `MinigameEvery` (3) less one floors without one, the next floor that can hold one has one whatever its roll. The kind comes from `MinigameCatalog.Pick` (every kind as likely, except that the match's first, the first floor with one, is never one of `MinigameCatalog.NeverFirst`) and it follows a random room, never the one
  before the boss's. A floor written with `FloorDef.Minigame`/`MinigameAfterRoom` always has that one (tests use it). When that room empties,
  `Delve.ClearTheDead` marks the kill `DealtHit.MinigameAhead`, and `MatchEngine` calls `DungeonRun.StartMinigames`: each
  party member not already away gets their own `Minigame` (`MinigameStarted`), its intro once the kill beat ends. A
  `Minigame` keeps the timing every game shares (`IntroAt`, `PlaysFrom`, `EndsAt`, `FinishedAt`, `ResultEndsAt`); each
  game is a subclass with its own rules for a press, all timed on the server and only animated by the screen from the
  same numbers: `RuneLock` (the needle's angle from the press time and the turn it's on), `RuneEcho` (a "Simon says":
  the round's runes shown from `ShowFrom`, presses from `InputFrom`), `ChestShuffle` (a shell game: the round's
  `Swaps`, picks from `PickFrom`; the action button is the fifth chest, so `HandlePress` sends it to a mini game before
  a power-up; `MinigamePress.Lost` is a press that loses it), `RingPuzzle` (a picture cut into rings: A and D turn
  the `Selected` ring by a step, the action button moves out a ring; all `Offsets` 0 solves the round (`MinigamePress.Cleared`;
  it shows whole at `WholeAt`, a `WinPauseSeconds` later, as does a win: `Minigame.ResultFrom`), and the next
  one, a ring more, starts at `RoundStartsAt`) and `Tuner` (four sinking bars, one per answer button: a press raises one
  by `Step` (`MinigamePress.Nudge`, silent); each `TunerBar` sinks steadily from its last press, so when all four were in
  their zones together for `HoldSeconds` is worked out exactly (`Tuner.WonAt`), and the tick can win it with no press:
  `Minigame.WinDue`, before the time limit, raised as a winning `MinigamePlayed`) and `PopQuiz` (questions about the
  player's own run, written when it starts from the `PopQuizFacts` that `DungeonRun.PopQuizFactsFor` gathers: their
  floor, the monster whose death led to it, their name, hero, kills, lives, their last question's answer, the boss of the
  floor above, each with three of the same kind to mix it up with; `RightNeeded` right wins, `Strikes` wrong loses, and
  presses wait out each answer's reveal until `AskedAt`. The snapshot's `PopQuizView` never carries the right answer to
  the question up, only to the last one answered) and `HotPotato`, the one game the party plays together
  (`MinigameCatalog.GroupOnly`): `HotPotato.Deal` gives each player a seat (a `HotPotato`, the timing every game has)
  round one shared `HotPotatoBomb` (who holds it, the runes they press to throw it on to the next seat, a fumble's dead
  buttons). The fuse is a random time between `FuseShortest` and `FuseLongest` and is every seat's time limit, so the
  holder's go is lost by the limit (`MinigamesDue` takes `BlastShare` of their max HP, never the last of it:
  `Adventurer.Blast`) and the others' are won then (`HotPotato.WonAt`). The snapshot never sends the fuse before it goes:
  `MinigameView.EndsAtMs` is the longest it could be until then, and `HotPotatoView` has the shortest and longest. With
  fewer than two in the party to play it (a solo game, a racer, a party down to one), `DungeonMap.MinigameFor` swaps in
  a stand-in, fixed per floor by the match's seed (`MinigameCatalog.StandIn`: never the pop quiz). `HandlePress` sends
  answer buttons to `PlayMinigame` (`MinigamePlayed`); the tick's `MinigamesDue` loses those out of time (`MinigameLost`)
  and ends those whose result has shown (`MinigameOver`): a winner gets a reward offer (`RewardOffer.ForMinigame`), the
  others their question back (in a party they wait for the rest instead, and all face the next monster together: see
  floor rewards' `Regroup`). **The clock:** while `Adventurer.IsAway` (a mini game, or a reward to pick) for anyone
  (with a clock per side, anyone on that side: `DungeonRun.ClockStoppedFor`, `PartyClock.Hold`),
  `DungeonRun.ClockStopped` is true and `MatchEngine.HoldTheClock` pushes `PhaseEndsAt` back every tick, so everything
  that checks the clock works as normal; `ClockHeldFor` adds it up. Each time a clock stops or starts again the tick
  raises `ClockHeld`: often nothing else happens on that tick, and without an event the screens wouldn't be sent the
  change (a clock left counting on, or frozen). Time earned while it's stopped shows on it at once. Snapshots: `YouView.Minigame` (`MinigameView` with
  each game's part, `RuneLockView`), `DelveView.Minigame`/`MinigamesWon` for the main screen, and
  `MatchSnapshot.ClockStoppedLeftMs`/`ClockHeldMs` (`UI.matchClock` shows a stopped clock; the "+10s" pop leaves the held
  time out). Screens: `js/dungeon-minigames.js`, `css/dungeon-minigames.css`; sounds in `RoomSoundService`.
- **Forks and special rooms** (room types: `Fork`, numbers in `MinigameSettings.Fork`/`Treasure`/`Trap`/`HighStakes`).
  `DungeonMap.ForkOn` rolls each floor reached that ends in a boss by `ForkChance` (config/dungeon.json, 50%), loops
  included, from its own seed (taken after the affixes', so adding it changed no layouts): a `ForkPlan`, the two different
  rooms behind doors A and B, the same for every party. The doors look the same: nothing says which room is where until
  one opens. `Delve.ClearTheDead` marks the kill that brings
  that boss up `DealtHit.ForkAhead`, and `MatchEngine` calls `DungeonRun.OpenFork`: everyone in the party not away or out
  shares one `Fork` (`Adventurer.Fork`, so `IsAway`: the clock stops, the hourglass waits), its doors up once the kill beat
  ends (`ForkOpened`). The boss isn't seen before the doors: that kill is a plain "kill" beat (`BeatSecondsAfter`, `ToBeat`;
  no walk, no NEXT UP, no boss sounds or main screen banner), and when the room's over `MinigamesDue` plays the boss's
  entrance on its own (`DungeonRun.BossEnters`, `Adventurer.BossEntranceAt`, `BossEntered`): a "boss" beat with
  `BeatView.Entrance`, started `BossCurtainSeconds` back, so the 2D curtain (`DungeonBattle.entrance`), the 3D leap
  (`showBoss`) and the sounds keep the boss beat's timing without its kill; alone, a reward won in the room comes up
  after it. In a party the room's a `Regroup` (`ForkRoom`): a reward won is picked as the room ends, whoever's done
  waits, and `RegroupsDue` plays the entrance for everyone at once (`DelveView.BossEntranceAtMs` tells the main screen
  when to announce the boss). `HandlePress` sends their answer buttons to `DungeonRun.VoteDoor` (`DoorVoted`): A the
  first door, B the second, once each, from `VotesFrom`. It's decided when everyone's voted or at `EndsAt` (`Fork.Decide`:
  most votes, a tie to the door voted for first, none at random; `ForkDecided`), and at `RoomFrom` (the door's opened)
  `DungeonRun.ForksDue` starts the room behind it for each of them (`MinigameStarted`). The rooms are mini games that are
  never rolled (`MinigameCatalog.Rooms`, made by `CreateRoom` with questions the player's own stream gives up:
  `QuestionStream.TakeExtra`, so the fight won't ask them again): `TreasureRoom` (a lightning round; a win opens the chest,
  `DungeonRun.OpenChest`: a power-up in their hands, or a potion with their hands full; `WinEarnsReward` false),
  `TrapRoom` (true/false statements made from four-answer questions: one answer shown, true half the time; each miss
  `Blast`s `MissShare` of their HP, and none at all wins it: a full heal, `WinEarnsReward` false) and `HighStakesRoom`
  (bet or pass: `MinigamePress.Left`, over with nothing won or lost; a wrong answer `Blast`s `PenaltyShare`). High Stakes
  asks its own bank of brutal questions, kept out of the database (`HighStakesQuestions`, config/high-stakes.json, loaded
  by `HighStakesContent` and checked by `QuestionRules`; `MatchHost` hands it to each `MatchEngine`, which keeps the
  ones in the match's categories when there are any: `HighStakesQuestions.For`), in a shuffled order per match, answers
  shuffled; with none, a hard one from the stream. The trap's statements and High Stakes' choice and question run clocks of
  their own inside the time limit: `Minigame.Due` (from `Overdue`), checked every tick by `DungeonRun.MinigameClocksDue`
  and heard like presses. `DungeonRun.AfterRoomPlay` does what a room does to the player. After the room, the fight goes
  on with the boss. Snapshots: `YouView.Fork` (`ForkView`: how many doors, and the room only once it's decided),
  `MinigameView.Treasure`/`Trap`/`HighStakes` (never a right answer, or a statement's truth, before it's answered),
  `DelveView.Minigame` "Fork" for the main screen. Screens: `js/dungeon-rooms.js`, `css/dungeon-rooms.css`; Q.U.E.R.I.E. has
  `ForkOpen` and the rooms' moments.
- **Affixes** (`Affix`, numbers in `AffixSettings`, `"Game:Dungeon:Affixes"`). From `AffixFromFloor` (4) on, loops
  included, each monster that isn't a boss has `AffixChance` (35%) of a twist (config/dungeon.json; `Affixes` lists the
  ones in play, all by default): `DungeonMap.RoomAt` rolls each place (floor, room, slot) from the match's seed, so every
  party meets the same ones, and puts it on the `Encounter` (`Foe.Affix`). Speedy: a shorter hourglass
  (`DungeonRun.HourglassSecondsOf`, `SpeedyHourglass`). Armored: a slow right answer does `ArmoredShare` (`DealtHit.Armored`).
  Vampiric: it heals by `VampiricShare` of what its hit took (`TakenHit.Drained`). Screens: `MonsterView.Affix`, the badge
  (`DungeonView.affixBadge`), a hint on the question screen's plate, the beat's notes and a tint in 3D (`affixGlow`).
- **Each floor's questions.** A floor's `Questions` weights (`{ "Easy": 80, "Medium": 20 }`) pick each next
  question's difficulty (`DungeonRun.NextDifficulty`, by the adventurer's floor); `QuestionStream.Record` takes it
  and gives the first question of that difficulty not yet asked (any, if none is left), and `QuestionStream.Prefer`
  picks the first question. Difficulty doesn't change damage (every right answer starts from `HitDamage`). Past the
  last floor the rooms loop round but the questions keep getting harder (`DungeonMap.QuestionsOn`: each floor deeper moves
  `LoopQuestionShift` points of the last floor's mix a step harder), rather than going back to the first floor's easy mix.
  Without weights the match's chosen difficulty comes first, as in Classic
  (the kiosk's difficulty only matters there now).
- **Power-ups** (`PowerUp`): Potion, Fireball, Freeze, 50/50, Shield, Time Crystal, Phone a Friend, Fog Bomb, Tiny Hourglass,
  Mirror Shield, Lucky Dice, Shuffle Hex, Cursed Question. Each
  adventurer holds one (`Adventurer.Held`). A kill drops one `PowerUpDropChance` of the time (10%; a boss
  always) and every `PowerUpStreak` (10) right answers in a row earn one, only with empty hands: about 3-4 a
  session, one every 10 or so answers (`DungeonPacingTests` checks it)
  (`DungeonRun.FindPowerUp`; it's recorded on the hit as `DealtHit.Found`). The action button (the fifth
  button, `ButtonPress.Action`) uses it: `MatchEngine.HandlePress` hands it to `DungeonRun.UsePowerUp`. A
  Potion goes to whoever in the party needs it most (a downed teammate gets straight up); a Fireball
  multiplies the next right answer (`FireballMultiplier`); a Freeze holds the hourglass (`FreezeSeconds`,
  then it starts over); a 50/50 hides two wrong answers of the current question, which the snapshot
  sends as `QuestionView.Hidden` (wrong ones only) and presses on them are ignored; a Shield blocks the
  next hit (`TakenHit.Blocked`, no damage, the streak survives); a Mirror Shield does too, before a Shield when both are
  up (`TakenHit.Mirrored`), and bounces the blow back: the monster takes `MirrorShare` of it (`Delve.Reflect`, never its
  last HP, so kills still come from answers; `TakenHit.Reflected`); Lucky Dice roll on the next right answer
  (`LuckyDiceChance`: `LuckyDiceMultiplier` times the damage, otherwise none; `DealtHit.Dice`); a Time Crystal adds
  `TimeCrystalSeconds` to the clock (solo games only). Between players (`DungeonRun.CanFind` keeps each to the games it fits): Phone a
  Friend (with teammates) puts the caller's question on a free teammate's screen (`Adventurer.CalledFriend` /
  `AnsweringFor`, `YouView.Helping` with `Phoned`); `HandlePress` sends that teammate's answer buttons to the caller's
  stream (`DungeonRun.CallerFor`: their answer is the caller's), their own hourglass waits, and the call ends on an answer or
  a timeout (`AfterTurn`) or when either can't go on (`EndStaleCalls`, each tick). The ones aimed at a rival
  (`PowerUps.IsAimedAtRival`: a race or a team battle) go to the leading rival the engine picks by score
  (`MatchEngine.LeadingRivalOf`, among those `DungeonRun.CanBeSabotaged`), and land in `DungeonRun.LandSabotage`: a Fog
  Bomb blurs their answers for `FogBombSeconds` from when their question is up (`DelveView.FogFromMs`); a Tiny Hourglass
  makes their hourglass run out in half the time it had left (`Adventurer.HalveHourglass`, the next one if it was
  stopped); a Shuffle Hex waits (`Adventurer.HexPending`) until their question has been up `ShuffleHexAfterSeconds`, then
  the tick's `DungeonRun.HexesDue` swaps its answers, every one moved (`QuestionStream.ShuffleCurrent`: the question's
  own answers and right answer change, so presses, a 50/50's crossed-out answers, which `Adventurer.Hexed` moves with them,
  and every screen agree; `QuestionHexed`, `QuestionView.HexedAtMs` for the swap's animation); a Cursed Question makes
  the next question to come up on their screen a hard one: during a battle beat the one about to come up
  (`QuestionStream.SwapCurrentFor`), otherwise the one after the one up (`Adventurer.CursedQuestion` is that number either way;
  `DungeonRun.DifficultyAfterAnswer` picks a hard one for it as the answer is recorded), marked by `QuestionView.Cursed`. A Shield soaks any of them (`PowerUpUse.Blocked`, `Adventurer.LastSabotage`); a Mirror Shield
  sends it back to land on the thrower (`Adventurer.MeetSabotage`, `PowerUpUse.Reflected`, `Sabotage.Reflected` on the
  rival and `Bounced` on the thrower; a bounced one lands whatever the thrower has up). The target's
  screen pops, the main screen shows a banner and the Host comments. With nobody to call or aim at, it stays in hand.
  The screens show the slot, the armed effects and a pop per use (`js/dungeon-powerups.js`).
  `POST /api/dev/powerup/{stationId}/{powerUp}` hands one out for testing (the dev buttons page has buttons).
- **The arcade lobby** (`Core/Arcade`). Games start at the stations: `Lobby` (one per room) is every
  station that isn't in a game, as a `LobbySeat` stepping Idle, Hero, Photo, Game, Category, Waiting, and
  the one `LobbyGroup` (a party, race or team battle, with its `LobbyCategory`) that may be forming. A
  battle is joined on the host's team (`GameChoice.Join`, side 0) or the other (`JoinOtherSide`, side 1);
  with nobody on the other side it starts as a party, and if the host's team empties the other becomes
  it (`LobbyGroup.Host` is the first on side 0). Like `MatchEngine` it's pure: time is passed in, presses
  and card swipes go in, and it hands back `LobbyStart`s. `LobbyStart.ToSetup` makes the `MatchSetup`:
  solo and race are free-for-all, a party is one team in 2v2 Combined (a single team is allowed: a co-op
  party), and a battle is one team a side, each named after its first player. The categories on offer (`Lobby.SetCategories`) are refreshed by `LobbyHost` every minute. `Heroes` lists the five heroes (`SeatSetup.Hero`, then `Player.Hero` and
  `PlayerView.Hero`); `HeroNames` makes up names. On the server, `ButtonRouter` sends a press to
  `MatchHost` when its station is playing (`IsPlaying`), and to `LobbyHost` otherwise. `LobbyHost` drives
  the room's `Lobby` (held by `Lobbies`, behind one lock), ticks with `MatchTicker`, looks cards up (a new
  card is registered with a made-up name) and starts games with `MatchHost.StartMatchAsync` (every active
  category). `LobbyBroadcaster` pushes the change. Every `ScreenState` carries the room's `LobbyView`.
  Settings: `Game:Arcade` (`LobbySettings`).
- **Hero photos** (a player's face on their hero). At the stations the photo is the lobby's Photo step,
  right after the hero (`LobbySettings.HeroPhotos`, `PhotoSeconds`), following the venue's rule for games
  (`Lobby.SetPhotoRule`, set by `LobbyHost` from the game rules: `LobbyPhotoRule.Off` in Classic or with
  `Dungeon.HeroPhotos` off, `AskFirst` with `PhotoByDefault` off: the step asks, `PhotoTakeAt` null until
  ACTION). The seat's `PhotoTakeAt` goes out as `LobbySeatView.PhotoTakeAtMs`, the station takes it
  (`HeroCamera.followLobby`) and sends it, with that `takeAtMs`, to `PUT /api/photos/lobby/{stationId}`,
  which `PhotoStore` keeps by station (`KeepLobby`) while `Lobby.PhotoArrived` counts it (only for the
  take it's on: a late upload from a replaced take is refused) (`LobbySeat.HasPhoto`, `PhotoVersion`; screens fetch
  `GET /api/photos/lobby/{stationId}/portrait`). ACTION keeps it, B retakes, D drops it; a station without
  a camera posts `.../skip`, refused while another screen open as that station has one (station screens
  tell the hub after each join: `GameHub.ReportCamera`, `ScreenRegistry.AnyWithCamera`). Its camera coming on (`POST .../lobby/{stationId}/camera`, `Lobby.PhotoCameraOn`)
  lets `LobbyHost.Tick` play the "3, 2, 1" and the shutter on its speaker (`Lobby.PhotoCountdowns`,
  `RoomSoundService.PlayPhotoCountdown`, the same sounds as the intro's). `LobbyHost` forgets a lobby photo as soon as its seat has none, and when a
  game starts moves its players' photos into the match (`TakeLobby`, then `Keep` under the new match id in
  `StartMatchAsync`'s `created`, before any screen hears of it). `SeatSetup.Photo` tells the
  engine what the lobby settled (`Player.PhotoFromLobby`: brought one, `Photo` 1, or chose none,
  `PhotoDeclined`): it schedules no intro photo for them, offers none, and their intro ACTION does
  nothing. In a game without photos (`MatchRoster`'s `takesPhotos`) the lobby's photo doesn't count.

  A kiosk game takes them in the intro (`DungeonSettings.HeroPhotos`, `PhotoByDefault`,
  `PhotoCountdownSeconds`). By default the engine schedules everyone's photo when the intro starts
  (`Player.PhotoAt`: `PhotoLead` plus the countdown). The action button in the intro says no
  (`PhotoButton`: `Player.DeclinePhoto`, `PhotoDeclined`): the photo is off for the match, and one already
  taken is dropped. Asking first instead (`PhotoByDefault` false), the button says yes while
  `PhotoOfferEndsAt` hasn't passed (`PhotoAsked`), and a second press says no. The snapshot tells the station
  (`YouView.PhotoOfferUntilMs`, `PhotoAtMs`). The station tells the server when its camera is on
  (`POST /api/photos/{matchId}/{stationId}/camera`, `MatchEngine.PhotoCameraOn`); only then does `Tick`
  raise `PhotoCountdown` (3, 2, 1, then 0 for the shutter), so a station without a camera stays quiet.
  `js/hero-camera.js` takes the photo at `PhotoAtMs` and makes two pictures, both sent to
  `PUT /api/photos/{matchId}/{stationId}` (a form):
  - **face**: `js/face-cutout.js` finds the face with MediaPipe's Face Landmarker (vendored in
    `lib/mediapipe`, run in the browser), cuts it out along its outline and lays it out the same way every
    time: eyes level and a set distance apart, with eyes, mouth and chin at set heights. It also says how far
    the head is turned (`FaceCutout.find`): after the countdown the camera keeps looking, for up to 2.5 s, for
    a face looking straight at it (`FaceCutout.STRAIGHT`), since a turned one comes out stretched on every hero.
  - **portrait**: `js/battle3d/portrait.js` renders the knight's head wearing that face, for every screen
    that draws in 2D. No face found: nothing is sent.
  - **sheet**: the same head animated (`heroSheet`): a WebP of 16 frames across, three rows (the idle with a
    blink in its last frame, a cheer grinning, a hit reaction wincing; `SHEET`). Left out where the station
    can't draw in 3D (`HeroPicture.Sheet` is null and the screens show the still portrait).

  `PhotoStore` keeps them in memory only, never on disk or in the database, and forgets them when the player
  says no or the match ends (it's an `IMatchBroadcaster` for that). `MatchHost.PhotoTaken` then `MatchEngine.PhotoTaken` count the
  photo (`Player.Photo`, sent as `PlayerView.Photo`, raising `PhotoTaken`). Every screen fetches what it needs
  once per number (`GET /api/photos/{matchId}/{stationId}/{face|portrait|sheet}`, via `js/hero-photo.js`) and keeps it as
  an in-memory blob URL (the server sends it `no-store`). The portrait shows on the plate, the lanes, the party
  list and the intro line-up. The station's 3D knight wears the face (`Actor.wearFace`, `js/battle3d/face.js`):
  - the front of that knight's head (its own copy) is split off into a face mesh on the same skeleton, so it
    moves exactly as the head does;
  - only the face is split off: the skin-coloured part of the head (read from the head's own picture) and what
    the skin has on both sides (eyes and mouth; on an open face only dark ones) and, on the rogue and the
    ranger, the brown brows (`face.brows`, a band above the eyes); a hood, hair or a beard stays the hero's own;
  - the knight's own eye, brow and nose bumps are smoothed to the face's curve, and the triangles that turns
    over are dropped;
  - the photo is shown on the knight's skin colour, redrawn so the player's eyes, mouth and chin land where
    `MODELS.hero.face` says, and fades into the skin at the bottom edge. Every
    adventurer's head has the same shape, so two layouts fit them all: *helmeted* (the knight, the barbarian:
    the middle of the face, its chin squashed up where the helmet or beard hides it) and *open* (everyone else:
    the whole face, hairline to the bottom of the chin, curving back under it); `/dev/faces` shows where a face
    lands on each hero (a test card, `?photo=`, or `?camera` for the PC's camera).
  - **Expressions.** `js/battle3d/expressions.js` redraws the face blinking, grinning, wincing, shocked and
    knocked out (every face is laid out alike, so the eyes and mouth are where FaceCutout puts them: the eyes are
    covered with the face's own skin and drawn shut, the mouth covered and drawn as a cartoon one: an open smile with
    teeth, gritted teeth, an O; a real mouth bent into shape didn't show on a small head). `paintFace` makes a
    texture of each, and `Actor.express` swaps the face's map every frame: `heroFaceIn` (beats.js) times them
    to the beat (a grin as the blow lands, a wince as the monster's does, X X once downed), `blinking` adds a
    blink every few seconds, each face on its own beat, and `Others.faceOf` does the same for teammates.
    `/dev/faces?expressions` shows them (on `js/dev-face.js`'s drawn face without a photo), and
    `/dev/battle3d?face=drawn` wears one in the fight.

  `RoomSoundService` plays the countdown's blips and the shutter on the station's speaker. A station names
  its camera with `?camera=` when one PC drives several.
- **Faces on everyone's screens.** `HeroPhoto.portrait` (a player's hero photo, or their hero's picture,
  animated: their sheet, or their hero's own `media/heroes/{hero}-sheet.webp`, played by `css/hero-photo.css`
  as a sprite animation timed from the clock so redraws carry it on; a still until a photo's sheet is in)
  is used wherever a player shows. A reaction (`react`: a cheer or a wince) plays once, from when it began: a
  lane's at a kill or a blow (`DungeonView.lane`), a banner's and a feed caption's from their own `--t0`. It's used party members, the main screen's lanes, banners
  (`DungeonView.noteMoments`), line-up and results, and the station's final places. `js/dungeon-feed.js`
  watches the other players in the snapshot (each one's `Delve.LastDealt`, `LastTaken`, floor, and the
  standings) and shows the moments that matter to you (a revive, a teammate down, a party combo, a boss
  slain, being overtaken) with their face, one at a time, in a caption across the top of the monster's
  room (`DungeonFeed.caption`, drawn by `DungeonEncounter.view`), never over your own fight. In a race or a battle the
  monster wears a rival's face (`Battle.maskFoe`, `Actor.wearMask`: their "face" picture as a sprite on
  the monster's `Head` bone).
- Heroes in 3D: `HEROES` in `js/battle3d/models.js` (KayKit adventurers on one rig: their gear, the
  part dyed the station's colour, their attacks, where a face goes). The station's fight shows the
  player's own hero (`Battle.show`); `js/battle3d/portrait.js` draws heroes as pictures, and `/dev/heroes`
  draws each hero's card, portrait and animated sheet for `media/heroes` for the screens that draw in 2D ("Save
  all" writes them there through the dev-only `PUT /api/dev/heroes/{file}`).
- The other players in your 3D fight (`js/battle3d/others.js`, `Others.update` every frame). Teammates with
  a delve of their own (`PlayerView.Delve`) stand in your room, in their heroes, faces and station
  colours (`Battle3D.show`'s `colors`). When a teammate's `lastDealt.Number` goes up they dash in and
  strike, and your monster flinches (`showIdle`'s `foeFlinch`). A new `lastTaken` makes them reel, and
  `downedUntilMs` keeps them on the floor. A rival's moment in the caption (`DungeonFeed.showing` with
  `rival`) pops their hero up beside your monster, cheering. None of it is a beat: it's timed from when the
  screen saw it and never holds up your question. `/dev/battle3d?team=pugilist,wizard` and `?cameo` preview it.
- Events: `MonsterHit`, `AdventurerHit`, `AdventurerGotUp`, `PowerUpFound`, `PowerUpUsed`, `PhotoAsked`,
  `PhotoDeclined`, `PhotoTaken`, and from `Tick`: `QuestionShown` when a battle beat ends, `HourglassCountdown`, and `PhotoCountdown`
  (alongside the usual `AnswerGiven`).
- **The room joins in.** `RoomSoundService` plays each fight as a timed sequence that lands with the
  beat's picture (the blow at 0.19 s, the burst at 1 s, the floor or boss under the curtain, the loot with
  its card; the moments in `css/dungeon-battle.css`'s table), plus block, loot and power-up sounds, and
  `Audio:BossMusic` while anyone in the room fights a boss. `RoomOutputCoordinator` turns a station's
  answer LEDs off while its beat plays (presses don't count then) and on again at `QuestionShown`, lights
  the action button while they hold a power-up, and sends the room the `Boss` lighting cue (6) while
  anyone in it faces a boss.

- **Battle beats.** After every answer the next question waits a moment while the screen shows the
  fight (`DungeonRun.BeatSecondsAfter`: `HitBeatSeconds`, `HurtBeatSeconds`, `KillBeatSeconds`, `RoomBeatSeconds`,
  `FloorBeatSeconds`, `BossBeatSeconds`). It's simply the next question's `CurrentShownAt` moved later: presses before it
  are ignored like any press before a question appears, and the hourglass starts when it shows. The
  clocks keep running (time per kill and the round length allow for it). `YouView.Beat` tells the
  station what to play (`hit`, `kill`, `floor`, `boss`, `hurt`, `downed`) and from when to when; hits
  carry what the scene needs to draw them (`DealtHit.MonsterSprite`, `MonsterHpLeft`, `TakenHit.HpLeft`).
  In a party every kill is played on every screen together: `DungeonRun.PartyKilled` gives each standing teammate
  not away the killer's kill beat from the same moment (`Adventurer.WatchedKill`), and their question comes back
  after it, fresh, for the monster that's up now. Their snapshot's `BeatView` carries the killing `Hit` and who
  landed it (`By`, a name; or `ByPoison`). Without it the next monster swapped in under a teammate's question
  while the killer's screen was still playing the death. A kill beat ends by announcing what's next
  (`DungeonBattle.upNext`): NEXT UP and the next monster's bar, or ROOM 3 OF 4 when the kill emptied the room.
  That kill (`DealtHit.RoomCleared`, with no boss or mini game ahead) gets the longer `RoomBeatSeconds` (3 s): the
  walk (`DungeonBattle.walks`), where the hero runs on and the dungeon scrolls past until the next room's monsters
  are in front, so the question comes back with the new fight already there.
  The game opens with one too (`OpeningBeatSeconds`, 4.3 s; beat `enter`): when Playing starts every first question
  waits for it (`MatchEngine.OpeningFrom`/`OpeningEndsAt`) while the station comes up out of the countdown's dark on an
  empty stretch of corridor, the heroes run in, then run on to the first room, the walk's moves: the corridor scrolls
  and the first room's monsters come in with it, standing where they'll fight (`DungeonBattle.opening`, 3D:
  `showOpening` and `openingWalkAt` in `js/battle3d/beats.js`), then FIGHT!. During the intro the station loads the
  models the opening needs (`Battle3D.preload`), so nothing pops in partway through it. Unlike the other beats the clock waits for it (exactly its
  share of each tick: `MatchEngine.OpeningShare`), so it costs no paid time. Tests have it off unless they pass `opening: true`.

New dungeon rules (time, power-ups, revives) belong in `DungeonRun`, not in `MatchEngine`.

Floors and monsters are content in `config/dungeon.json`, loaded into a `DungeonMap` at startup (a
broken file stops the server with the problem spelled out). Past the last floor the dungeon loops
with tougher monsters. Snapshots carry a `DelveView` (on `PlayerView`, `TeamView` and `YouView`): one
adventurer's fight, combining their party's delve (floor, monster, kills, `LastHit` by anyone in the
party) with their own HP, hourglass and hits, plus `Party` (every member's HP and revive progress).
`TeamView.Delve` is the whole party's fight for its main-screen lane. While a player is downed in a
party, `YouView.Helping` carries a standing teammate's question so they can shout the answer (the one
exception to "a player only sees their own question"; it never includes the answer). Its `Path` lists
every monster of the current Depth down to its boss (the screens' icon trail);
`js/dungeon-view.js` draws the station fight screen and the main screen's lanes from it, and
`js/pixel-sprites.js` draws placeholder pixel monsters until real art is dropped in (a monster's
`Sprite` can be a picture path).

Q.U.E.R.I.E.'s remarks at the stations are picked on the server, so recorded lines can later play on the room
speakers from the same choice. After each answer (and each hourglass running out) `MatchEngine` asks
`DungeonRun.Commentate`, which describes the moment (`QuerieScene`: right or wrong, slow, HP, lives, the misses in a
row, the boss, the floor, the teammates' answers just now, a rival side ahead) to `Querie`. `Querie` decides whether
he speaks (`QuerieMoment`; ordinary moments by chance with a gap per player, big ones always, party-wide ones with a
gap per party) and picks the line, from its own `Random` so his chatter never changes the fight's dice. The `Quip` goes
on `Adventurer.LastQuip` for the player (and every teammate when it's party-wide) and out as a `QuerieSpoke` event;
snapshots carry it as `YouView.Quip` (`AboutYou` false for a remark about a teammate), and `DungeonView.querie` shows
it in place of the feedback line for `QUIP_MS`. In the mini games `MatchEngine` asks `DungeonRun.CommentateMinigame` at
each moment (its opening, said as the intro starts; a press's `MinigameBeat`; the time running out), and
`Querie.ReactToMinigame` decides (openings by `MinigameStartChance`, wins and losses always, misses like ordinary
moments; in the pop quiz every wrong answer, with `{answer}` the right one, and a name forgotten its own moment; the hot
potato has its own opening, its blast, and the others' escape, with `{holder}` who it went off on; each special room has
its own opening, the trap a line now and then as it springs, High Stakes one for each way it ends; the doors of a fork
get one as they come up, `DungeonRun.CommentateFork`; on a party's waiting screen, the tick's `DungeonRun.CommentateWaits`
asks `Querie.WaitRemarkDue`, then `ReactToWait`, for everyone waiting `WaitQuipAfterSeconds` (from `Adventurer.WaitingSince`), then every
`WaitQuipEverySeconds`: `WaitingOnPick` or `WaitingOnPlay`, `{name}` whoever they're waiting for, "Bob and Cat" for two;
once they've stopped waiting `SnapshotBuilder` stops sending one of those). The
station shows it in the mini game's own slot (`.dg-mg-querie`, a fixed height so the game never moves), over the intro
and result veils. Lines are content in `config/querie.json`, loaded at startup by
`Server/Game/QuerieContent.cs` as `QuerieLines` (a missing file: he keeps quiet; tests pass `querie:` to hear him).

### Adding a game mode

1. Add a value to `GameModeKind` (`Core/Modes/IGameMode.cs`).
2. Create a class implementing `IGameMode` next to the existing ones.
3. Add it to the `switch` in `GameModes.Create`, and to `GameModes.UsesTeams` if it uses teams.
4. Add tests in `tests/TriviaBattle.Tests/Modes/GameModeTests.cs`.

## What screens receive (the websocket contract)

On every change, the server sends each screen a **full snapshot** (`Core/Snapshots/MatchSnapshot.cs`),
not a diff. A snapshot is only a couple of KB, and a screen that reconnects or joins late is
immediately correct. Each snapshot carries `version`, and screens ignore anything older than
what they have.

Snapshots are built per viewer by `SnapshotBuilder`, which holds all the visibility rules:

- A player screen sees only its own current question (its team's in 2v2 Group), and only while Playing.
- Nobody but admin is told the correct answer to a question still on someone's screen.
- After answering, a player screen sees that question's correct answer ("It was B"): it's behind them.
- The main screen sees scores and *whether* answers were right, never *which* button anyone pressed.

Timers are sent as server-clock deadlines (`phaseEndsAtMs` is the match clock while Playing,
`lockedOutUntilMs` for lockouts). Screens count down locally after correcting for their clock
offset, so the server doesn't send a message every second.

One-off `MatchEvent`s (answer given, lockout ended) are also forwarded so screens can trigger
animations. A screen that misses one still shows the right state.

### SignalR messages (`Server/Hubs`)

| Direction | Name | Payload |
|---|---|---|
| screen → server | `Join(role, roomId, stationNumber)` | returns the current `ScreenState` |
| screen → server | `Ping(clientTimeMs)` | returns server time (clock sync) |
| screen → server | `ServerId()` | changes on every server start; a screen that reconnects to a different one reloads itself |
| screen → server | `ReportError(message)` | the screen's own errors, into the server log and the admin Live log |
| screen → server | `PressKey(key)` | dev only: simulated button |
| server → screen | `State` | `ScreenState { room, station, match, matches, cue }`. Room screens (main, kiosk): `matches` is every game running in the room, in station order. Player screens: `match` is their own game. Empty/null = lobby. `cue` is synced media to play (or null) |
| server → screen | `Event` | `ScreenEvent { type, matchId, phase, ownerId, stationId, placement }`, never contains answers |

Each screen joins one SignalR group (`ScreenGroups`): one per room for the main screen, one per
room for the kiosk, and one per player station. `SignalRMatchBroadcaster` builds a personalised
state for each group whenever a match changes. `ScreenStateFactory` builds every `ScreenState`,
whether a screen is joining or receiving a push, so the two can't disagree.

### Several groups in one room

A match is just a set of stations, so groups can play side by side (a solo on station 1, a trio on
2-4). `MatchHost` only refuses a station that's already in a game. Every `IMatchBroadcaster` gets
all running matches (`runningMatches`), so things the room shares look at the whole room:
- **Main screen:** one game = full layout; two = halves; three or four = quadrants (with three,
  the biggest group gets a whole half). Panels sit on the side of their stations.
- **Kiosk:** never locks; busy stations show their time left. Only "battle in progress" when every
  station is busy.
- **Intro video:** full screen everywhere only when the room was empty; otherwise just that
  group's station screens play it (`ScreenStateFactory.ForRoom` sends no cue to the main screen).
- **Station speakers, dungeon games:** the fight's sounds (`Audio:Dungeon`) instead of the right/wrong
  stingers, at the moment the battle beat shows it; floors, bosses, party combos and revives for the
  whole party.
- **Room speaker:** in-game music while anyone plays, victory only when the last game ends; a
  group's intro and early victory play on its own station speakers.
- **Room lights:** the busiest phase in the room wins (Playing or Continue, then Results, then Intro).

### Synced moments (intro video)

The server never streams video. It sends a **cue**: `{ id, url, startAtMs }`, meaning "this
video's first frame is at server time `startAtMs`". Screens sync their clocks with the server
(`Ping`, keeping the fastest of several round trips), so each one knows where the video should
be at any instant. `js/synced-video.js` keeps it there:
- Before `startAtMs`, the video stays paused on its first frame.
- A screen that joins late jumps to the right spot.
- Small drift is corrected by nudging playback speed; large drift by seeking.

In testing, five screens stayed within ~4 ms of each other, including one that joined after the
video had started.

Cues come from `ScreenStateFactory.CueFor`. Right now that's the intro video, which starts
`Media:IntroVideoDelaySeconds` after the Intro phase begins so every screen has time to load it.
To add another synced moment (e.g. a results fanfare), return a cue for that phase there.

**Starting a match is plain HTTP** (`POST /api/matches`), not a hub call. The kiosk then gets
validation problems back as an ordinary 400 response. Registering an RFID card is also HTTP
(`GET /api/players/rfid/{tag}`, `POST /api/players`). A station where someone is choosing a game at its own buttons
(the arcade lobby) is taken too: the kiosk shows it busy and the start is refused (`Lobbies.SeatedAmong`), or that
player would lose their place and their forming game couldn't start.

## Screens (`Server/wwwroot`)

Plain HTML, CSS and JavaScript with no build step. Every screen follows the same pattern:

```js
const connection = new ScreenConnection({ role: 'main', onState: render });
connection.start();
function render(state) { /* pick a view from state.match.phase and fill it in */ }
```

- `js/screen-connection.js` handles connecting, re-joining after reconnects, ignoring stale
  states, and clock sync (`connection.serverNow()`). It reloads the page when the server has
  restarted (so screens never keep running old page code after an update), and sends script errors
  to the server log (`connection.reportError(text)` for anything else).
- Diagnostics (`Server/Diagnostics`): `LiveLog` keeps the last 500 log lines in memory and
  `ScreenRegistry` tracks connected screens, for the admin Live log tab (`GET /api/admin/live-log`).
  Requests the server can't read (an automatic 400) are logged too, so an out-of-date screen shows up.
- `js/ui.js` has the shared helpers: `UI.escape()` (always use it for names), `UI.showView()`, and
  `UI.startCountdowns()`. Countdowns tick on their own from `data-ends-at` attributes, so render
  code just writes deadlines into the HTML.
- The kiosk (`js/kiosk.js`) holds only *form* state (choices not yet submitted). After a match
  starts it resets for the next group straight away; stations in a game show as busy.
- RFID: `js/card-reader.js` assumes a USB keyboard-wedge reader (it types the card id quickly,
  then Enter). A different reader type only needs that file changed.

Answer colors (A red, B blue, C yellow, D green) match the physical button pads and live in
`css/screens.css`.

**Station screens are portrait only, 9:16** (a standard monitor stood on its side, 1080 x 1920).
`/display/player/{n}` serves `screens/portrait-frame.html`, which shows the real page
(`/display/player/{n}/screen`, same query) in an iframe of exactly that shape, as big as the window
allows, with black bars around it (`js/portrait-frame.js`). Inside the frame `vw`/`vh`/`vmin` and
`window.innerWidth` are the frame's, so the station CSS and the 3D stage work unchanged and always lay out
as they will at the venue, whatever monitor a developer tests on. That's why it's a frame and not CSS: the
station styles use viewport units throughout, and those always measure the window. `/dev/battle` and
`/dev/battle3d` use the same frame. Two things follow: a link that should leave the station page needs
`target="_top"`, and the https switch for cameras moves the whole page (`HeroCamera.goSecure`), since a
framed page only counts as secure when the page around it is. Write station CSS for portrait only.

Dungeon screens: `js/dungeon-view.js` draws the main screen's lanes and hands the station's question view
to `js/dungeon-encounter.js` (`css/dungeon-encounter.css`), laid out like the design lead's example
(`docs/design/station-example.png`): the monster's nameplate and HP, the question scroll hanging from it,
the monster in its room with your hero beside it, the hourglass standing beside the answers (a rune box with the button's
symbol, and a framed answer, each), then you. The main screen has the Host, Q.U.E.R.I.E. (`js/dungeon-host.js`, `css/dungeon-host.css`): a face and a
speech bubble at the foot of the room screen, commenting on each big moment and filling the quiet with
idle quips (`dungeon.host*` in the copy, so a theme or licensed IP can bring its own host).
`dungeon-view.js` also draws the main screen's big moments (banners across the room for a floor
cleared, a boss, a revive, a party combo). During a battle beat the station shows `js/dungeon-battle.js`
instead: the fight full size, animated in `css/dungeon-battle.css`. Its animations are timed from the
beat's start on the server clock (`--t0`), its fade-out from the beat's end (`--t1`), and the next
question's arrival from that same end (`--q0`, `is-after-beat` in `css/dungeon.css`). Short effects
elsewhere are kept with their start time (`DungeonView.effect`), so a redraw halfway through never
restarts or cuts them. `/dev/battle` plays
every beat on a loop with made-up data (`?kind=boss&at=2100` freezes a moment) for tuning the animations.

Packs and hero classes on the 2D screens (all drawn from the snapshot, no rules): a pack's waiting monsters
(`Delve.Foes` after the first) stand small behind the one in front in a `.dg-pack` (the 3D scene hides it and
draws its own), and their strip of mini HP bars (`DungeonView.packStrip`) shows in both versions, under the
nameplate on the station and in the corner of a main-screen lane. The trail groups a pack's monsters as one
room and greys out the room's first (room's monsters - `foes.length`) slots. Poisoned monsters get a green
skull badge and a green HP bar everywhere. In the beat, each class's extra is a note in a fixed spot under the
damage number, so it reads over the 3D scene too (`DungeonBattle.notes`: a Wizard's SPLASH, a Healer's heal or
POISONED, a Warlock's patron's price, a Tank's ARMOUR); a heal also flashes the healed member's HP bar, and
reaches a healed teammate's screen as a feed caption. The Pugilist's stamp counts `ComboCount`. A Warlock's
revealed answer glows purple and the Host's line becomes the patron's whisper. A Ranger's next question slides
in over the end of the beat from `PeekFromMs` (`DungeonBattle.peek`, timed by `--p0`; `player-screen.js` also
redraws then), greyed until `ShownAtMs`. The plate shows the player's class (`DungeonView.classBadge`).

The fight in 3D (the default; `?view=2d` on a station, or a PC without WebGL 2, gets the CSS version; preview at
`/dev/battle3d`): the art direction is
3D models that read like 2D paintings (Hearthstone-like). `js/battle3d/` draws the room, the fighters and
the effects with three.js (vendored in `lib/three`, found through an import map) on a canvas behind the
station's HTML. The HTML marks where it goes with `data-stage`: `fight` on the beat's `.dg-battle`,
`portrait` on the encounter's `.dg-stage` while a question is up (the monster turns to face you, and the shot
takes in your hero too, nearer on the left, so the player always sees it; it bobs, sways and hops now and then:
`heroReady` in beats.js). Both fill
the station's `.dg-world`, everything above the player plate, edge to edge, and the station's words float over
the scene (the encounter's `.dg-hud`; the beat's top line). The element marked `data-focus` is the gap they leave
(`.dg-window` between the question scroll and the answers; the beat's `.dg-arena`): `Stage.focus()` measures it and
`aim()` shifts the camera so the question's shot (the monster and your hero), or the fight, lands there.
The words, damage number, flash, HP bar, the Host's line and the floor curtain stay HTML, so both versions
share them; `css/battle3d.css` hides what the 3D replaces. One file per job: `models.js` (which model and
clips each Sprite key uses; a key with no model stands in the room as its flat picture), `stage.js`
(renderer, camera, lights, room), `actor.js` (one fighter), `pack.js` (the monsters waiting in the room:
their spots, gliding up one when one ahead leaves, the next stepping up to the front after a kill),
`effects.js`, `beats.js` (the timelines) and `battle3d.js` (the entry point). Like the CSS version, every frame
is worked out from the time since the beat's server start (clips are set to a time, never left playing), so a
redraw can't put it out of step; `beats.js` keeps its moments in step with the table at the top of
`css/dungeon-battle.css`. During a beat the snapshot is already after the hit, so `packView` (battle3d.js)
works the pack back to how it stood when the blow landed. The hero classes show in 3D too: a Wizard's
splash sends bolts to every waiting monster (landing at the 190 ms impact), poisoned monsters glow green with
bubbles by their stacks, a heal sparkles on whoever it healed (you, or a teammate in `others.js`), the
Warlock's price drains purple from the hero, a Tank blocks (`Block_Hit`) instead of reeling, and the
Pugilist's swing grows with `comboCount`; a poison kill's beat (`byPoison`) has no blow: the monster chokes green and bursts
(`poisonKills`); a teammate's kill (`beat.by`) is the usual kill with your knight staying home to cheer while
theirs strikes (`others.js`). The walk: the room is a corridor of one stretch repeated (`ROOM_LENGTH`,
`models.js`: three stretches, in one group, `Stage.scrollRoom`). From 1150 to 2550 ms the corridor scrolls left by
exactly one stretch while the heroes run in place (`walkPose`, their `run` clip). The next room's monster
(`Battle.arrivalOf`, loaded at the beat's start) and its pack stand in their spots, still as far off as the
corridor has left to go. At the end the corridor goes back to 0, which looks the same, and that monster is handed
over as the one in front. Entrances: a monster that wasn't seen arriving (it came in behind a curtain, the reward cards
or a mini game) makes its `entrance` (`models.js`: run, rise, swoop, leap; a drop-in without one) the first time the
question's shot is up with it (`Battle.entranceMs`, `showEntrance`), the camera pushing in meanwhile. The boss beat
loads the boss at its start like the walk (`arrivalOf`); once its curtain lifts (2900, 3D only: `css/battle3d.css`) it
leaps in, lands with a slam and taunts as its nameplate comes in (`showBossEntrance`; the landing's sound is
`Audio:Dungeon:BossLands`). Between questions nothing stands quite still: a monster fidgets every 7 s or so (its
`fidget` clip, or a hop: `fidgetOf`), a boss stands in a rune circle that burns brighter with its charge
(`Effects.showBossCircle`), and the camera drifts a little (`aim`). Moments outside a beat (a poison kill on a screen in a longer beat, a teammate's heal) are
timed from when the screen saw them, as `others.js` does. The models are CC0 placeholders
(`media/models/CREDITS.md`) until the real art exists.

### Themes

Looks and wording are separate from layout. `css/screens.css` is the shared layout and only uses
CSS variables (tokens). Each theme folder (`wwwroot/themes/<name>/`) has two files:
- `theme.css` overrides the tokens and adds decorations, scoped to `[data-theme="<name>"]`.
- `copy.json` holds the screen text by key. `neon` is the base, and other themes override lines.

Screens never hard-code text. They call `Theme.text('player.correct', { points })` (`js/theme.js`),
which also HTML-escapes everything.

`ThemeService` keeps the active theme in the `AppSettings` table. It's part of every `ScreenState`,
and changing it in admin pushes a `Theme` message to all screens. `ScreenConnection` loads the
theme before the first draw and redraws when it changes. Details for designers and writers are in
[THEMES.md](THEMES.md).

## Buttons and hardware

- `config/buttons.json` maps each fixed button id to a station and answer letter:
  `buttonId = 10 + (player - 1) * 4 + answerIndex` for the answer buttons (10-25), and 26-29 for each
  podium's fifth button, the action button (`"Answer": "Action"`, `AnswerIndex` 4 = `ButtonPress.Action`).
  It lights (LED registers 216-219) whenever pressing it would do something (`RoomOutputCoordinator`).
  Keyboard stand-ins: `5` / `T` / `G` / `B`; on a station screen, `5` or Enter.
- Only `IButtonInput` implementations and `ButtonRouter` ever see raw button ids. Game logic
  only sees `{stationId, answerIndex}`.
- When the PLC register map is final, it gets mapped to these button ids in `config/plc.json`.
  Game code doesn't change.

`Server/Configuration/HardwareServices.cs` is the one place that picks the hardware:

| | Development (`Plc:Enabled` = false) | Venue (`Plc:Enabled` = true) |
|---|---|---|
| Inputs (`IButtonInput`) | `KeyboardButtonInput` | `PlcModbusButtonInput` (keyboard still works if dev tools are on) |
| Outputs (`IRoomOutput`) | `ConsoleRoomOutput` (logs) | `PlcModbusRoomOutput` |

**Outputs.** `RoomOutputCoordinator` is an `IMatchBroadcaster`, so it runs on every match change,
and turns match state into LED states (per button id) and a lighting cue per room:
- While Playing, all four of a player's buttons are lit, except during a wrong-answer lockout
  (for the whole team in 2v2 Group).
- At Results the winners' buttons blink.

Outputs only *remember* the wanted state. The PLC output writes it later from its own loop, so
the game never waits on the network.

**Room audio.** All sound is played by the server on the room's StarTech 7.1 card, using
RangerShack's audio engine, ported as-is to `Hardware/Audio` (NAudio):
- `AudioService`: one `MixingSampleProvider` feeding the card; each speaker is a mono zone routed to
  its output. It opens the card exclusive, then shared, then stereo fallback, and skips HDMI outputs.
  When Windows runs the device with fewer than 8 channels (a laptop or headset), it uses RangerShack's
  stereo test mode: every zone in both ears, except attract and sub, which would only double the room
  music out of step.
- `AudioChannel`: a zone with a music loop (decoded once to memory, so looping never seeks a file)
  and an effect on top.
- `Server/Audio/RoomSoundService` is an `IMatchBroadcaster` that maps match events to sounds
  (`RoomSound` per room: stingers as effects on the station zones, music loops on room + sub,
  victory and the intro as effects). It starts once the server is fully up, and only one server
  process per PC plays the audio. The Operator screen has live volume sliders (saved in AppSettings),
  the card's status and a test button per speaker.

Keep `Hardware/Audio` in step with RangerShack rather than reworking it here.

**PLC.** All PLC code is in `Hardware/Plc`. `PlcPollingService` is the single loop that owns the
Modbus connection. `PlcEventReader` is the press protocol (event counter, ring buffer, ack,
PLC-clock timestamps), and it's unit-tested against `FakePlcRegisters`. The protocol is
documented for the PLC programmer in [PLC-PROTOCOL.md](PLC-PROTOCOL.md), and `tools/PlcSimulator`
implements the PLC side.

## Database

SQLite through EF Core (`Server/Data`). Schema changes use EF migrations (see README).

| Table | Holds |
|---|---|
| `Categories`, `Questions` | The question bank. The four answers are four columns, so the data is readable in any SQLite browser. |
| `PlayerProfiles` | RFID card → player name |
| `Matches` | One row per match: mode, category, difficulty, times, aborted flag |
| `MatchTeams`, `MatchParticipants` | Final scores and ranks. A participant's score in a team mode is their contribution. |
| `MatchAnswers` | Every answer to every question (who pressed what, how fast, points) |

### Question editing and import (`Server/Admin`)

All admin endpoints live under `/api/admin/*` and use the `[AdminApiKey]` filter. The admin page
(`wwwroot/screens/admin.html`) has one script per tab in `wwwroot/js/admin/`, and all of them go
through `admin-api.js`. That script adds the key and turns server problems into readable errors.

- `QuestionRules` is the single definition of a valid question. Both the editor and import use it.
- `QuestionTransfer` reads and writes CSV and JSON packs. Import is all-or-nothing, reports problems
  by line number, and skips questions already in the category.
- The starter questions in `Data/Seed/` (one file per category) are loaded through the same importer. Each
  seed file *is* a JSON export.
- Uploaded pictures and videos get random file names under `wwwroot/media/questions/`, which is
  gitignored (it's venue data). The question stores the URL, and screens show it with
  `UI.questionMedia()`.
- The Insights tab (`GET /api/admin/insights?days=30`) reports the design doc's indicators from the
  match history: time in use (any game running, side-by-side games counted once), matches and seats
  filled, and for card holders (guests can't be followed) visits, average dwell time and how many came
  back on another day. The working-out is `Admin/Insights.cs`, a plain class with its own tests.

### When results are saved

`MatchHost` saves a match when the **Results** phase starts, because scores are final then. It
doesn't wait for the match to end, so the save finishes while Results is still on screen. An
aborted match is saved with `WasAborted = true`. Saving runs in the background after the lock is
released, so a slow disk never stalls the game.

### Leaderboards

There is no leaderboard table. `LeaderboardService` calculates the boards from match history
whenever they're asked for (`GET /api/leaderboards`). That keeps everything consistent: delete a
match and it disappears from the boards.

- There's one board per game mode, for today, the last 7 days, or all time.
- Free-for-all ranks individual scores, and a registered (RFID) player appears once, with their best.
- Team modes rank team scores, showing both teammates' names.
- Aborted matches and zero scores never count. `Leaderboards:RegisteredPlayersOnly` hides guests.

After saving, `MatchHost` checks where the match landed and pushes a `LeaderboardPlacement`
event, which the results screens show as "New high score!".
