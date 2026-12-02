using TriviaBattle.Core.Dungeon.Minigames;
using TriviaBattle.Core.Questions;

namespace TriviaBattle.Core.Dungeon;

/// <summary>
/// The combat numbers for Dungeon format. Bound from "Game:Dungeon" in appsettings.json.
/// Monsters' own numbers (HP, damage, hourglass) are in config/dungeon.json.
/// </summary>
public sealed class DungeonSettings
{
    /// <summary>Each adventurer's (or party's, in 2v2 Group) hit points.</summary>
    public int AdventurerHp { get; set; } = 100;

    /// <summary>
    /// The damage a right answer does, before the hero class's share, crits, combos and the rest. The same whatever the
    /// question's difficulty: a harder question doesn't hit harder (the screen never said why one hit was bigger).
    /// </summary>
    public int HitDamage { get; set; } = 25;

    /// <summary>
    /// A correct answer this fast is a fast answer: a critical hit, and what sets off the Healer's, Wizard's
    /// and Rogue's powers. A set time, the same for every question (the Tank gets longer: <see cref="ClassSettings.TankFastSeconds"/>).
    /// </summary>
    public double CritWithinSeconds { get; set; } = 3;

    /// <summary>A crit does this many times the damage (a Rogue's: <see cref="ClassSettings.RogueCritMultiplier"/>).</summary>
    public double CritMultiplier { get; set; } = 1.5;

    /// <summary>What each hero class can do (combos are the Pugilist's). Bound from "Game:Dungeon:Classes".</summary>
    public ClassSettings Classes { get; set; } = new();

    /// <summary>The rewards picked after a floor's boss, for a floor answered well enough. Bound from "Game:Dungeon:Rewards".</summary>
    public RewardSettings Rewards { get; set; } = new();

    /// <summary>The mini games a floor may have between two rooms. Bound from "Game:Dungeon:Minigames".</summary>
    public MinigameSettings Minigames { get; set; } = new();

    /// <summary>How chatty Q.U.E.R.I.E. is at the stations (his lines: config/querie.json). Bound from "Game:Dungeon:Querie".</summary>
    public QuerieSettings Querie { get; set; } = new();

    /// <summary>
    /// At 0 HP an adventurer is downed: their buttons are dead this long, then they get back up at
    /// full HP. When the whole party is down the monster heals. Each downing costs a life (<see cref="Lives"/>).
    /// </summary>
    public double DownedSeconds { get; set; } = 5;

    /// <summary>
    /// Each adventurer's lives: every time they're downed costs one, and downed on their last they're out (in a party they
    /// sit out, shouting answers to their teammates). When everyone in the match is out, the game is over: "Continue?",
    /// and a swipe (a new paid session) brings everyone back with all their lives. 0 = no limit (they always get up).
    /// </summary>
    public int Lives { get; set; } = 3;

    // Battle beats: after each answer the next question waits a moment while the screen shows the fight
    // (your hit, the monster's attack, a kill, the way down to the next floor). Buttons are dead and the
    // monster's hourglass waits meanwhile. The clocks keep running: time per kill and the round length
    // allow for it. 0 = no beat (the next question at once).

    /// <summary>
    /// The opening, after the intro's countdown: the dungeon fades in, the heroes run in, then on to the first room (its
    /// monsters come into view as they get there), FIGHT!, then the first question comes up. The clock waits for it (it's
    /// not paid time). The screens' moments fit this length (js/battle3d/beats.js, css/dungeon-battle.css).
    /// </summary>
    public double OpeningBeatSeconds { get; set; } = 4.3;

    public double HitBeatSeconds { get; set; } = 1.5;
    public double HurtBeatSeconds { get; set; } = 1.7;
    public double KillBeatSeconds { get; set; } = 2;

    /// <summary>
    /// A kill that empties the room (with no boss or mini game in the next): the kill, then the hero walks on and the
    /// dungeon scrolls past until the next room's monsters are in front of them.
    /// </summary>
    public double RoomBeatSeconds { get; set; } = 3;

    /// <summary>
    /// The hourglass's last seconds: from this many left the room hears each one counted down (3, 2, 1) and the
    /// station winds up for the monster's attack (the sand goes red, the screen's edges close in, the monster rears
    /// back). 0 = off.
    /// </summary>
    public int HourglassCountdownSeconds { get; set; } = 3;

    /// <summary>A floor cleared: the way down.</summary>
    public double FloorBeatSeconds { get; set; } = 3;

    /// <summary>
    /// The kill that empties the room before a boss's: the kill, the WARNING! curtain, then (in 3D) it lifts on the
    /// empty room and the boss leaps in, lands with a slam and taunts before the first question against it.
    /// </summary>
    public double BossBeatSeconds { get; set; } = 5;

    /// <summary>
    /// How far into the boss beat its curtain covers the kill (css/dungeon-battle.css, js/battle3d/beats.js). With a fork
    /// before the boss, the kill before it is a plain kill (the boss isn't seen before the doors), and the boss's
    /// entrance plays on its own after the room: the boss beat from here on, so every screen and sound keeps its timing.
    /// </summary>
    public double BossCurtainSeconds { get; set; } = 1.28;

    // In a party of two or more, a downed adventurer waits for their teammates: ReviveAnswers right
    // answers from them bring them back. PartyDownedSeconds is the safety net if nobody manages it.
    // When the whole party is down, everyone gets up after DownedSeconds.

    public int ReviveAnswers { get; set; } = 3;
    public double PartyDownedSeconds { get; set; } = 20;

    /// <summary>A party combo: everyone standing answers right within this many seconds of each other.</summary>
    public double PartyComboSeconds { get; set; } = 4;

    /// <summary>The hit that completes a party combo adds this share of the damage on top (1 = double).</summary>
    public double PartyComboBonus { get; set; } = 1;

    // Bosses power up. Against a boss, each adventurer's questions go round a cycle of BossChargeSteps: the
    // boss starts weak (its hit does BossWeakHit of its damage), builds up question by question to its normal
    // damage, and on the last step is at full charge: a miss (or too slow) then takes BossChargedHit of its
    // damage, a right answer staggers it (StaggerBonus more damage). Either way the cycle starts over. With the
    // default 3 steps the boss hits 50%, then 100%, then 250%. 0 or 1 steps = no cycle (always normal).

    public int BossChargeSteps { get; set; } = 3;
    public double BossWeakHit { get; set; } = 0.5;
    public double BossChargedHit { get; set; } = 2.5;
    public double StaggerBonus { get; set; } = 0.5;

    /// <summary>
    /// How hard a boss hits on a step of its charge (0-based): from <see cref="BossWeakHit"/> on the first step up to
    /// normal (1) on the one before full, then <see cref="BossChargedHit"/> at full charge. 1 with no cycle.
    /// </summary>
    public double BossHitAt(int step)
    {
        if (BossChargeSteps < 2)
            return 1;
        if (step >= BossChargeSteps - 1)
            return BossChargedHit;
        var building = BossChargeSteps - 2; // steps before full, after the first
        return building == 0 ? BossWeakHit : BossWeakHit + (1 - BossWeakHit) * step / building;
    }

    // Every Dungeon game runs on an arcade clock: one paid session starts at ClockStartSeconds and every
    // monster slain adds time, so the better you play, the longer you play: there's no cap, the session lasts
    // until the clock runs out. The defaults aim at 3-4 minutes for an average player: about two floors, two bosses. A party
    // kills faster, so its time per kill is scaled down to match (DungeonRun.SecondsEarnedBy). When the clock
    // runs out, a card swipe continues: a second paid session, ContinueSeconds long, picking up where they
    // left off. All of these can be changed on the Operator screen.

    public double ClockStartSeconds { get; set; } = 130;
    public double SecondsPerKill { get; set; } = 5;

    /// <summary>A boss kill adds this instead of <see cref="SecondsPerKill"/>.</summary>
    public double SecondsPerBoss { get; set; } = 15;

    /// <summary>A continue's clock: a new paid session's starting time, on the same floor with the same HP. 0 = no continues.</summary>
    public double ContinueSeconds { get; set; } = 140;

    /// <summary>How long "Continue?" waits for a swipe before going to the results.</summary>
    public double ContinueCountdownSeconds { get; set; } = 15;

    /// <summary>
    /// Monsters are tougher for a party: each member after the first adds this share of a monster's HP
    /// (0.75: two players face 175%, four face 325%). Time per kill is scaled to match.
    /// </summary>
    public double PartyHpPerMember { get; set; } = 0.75;

    // Power-ups (see PowerUp). One held at a time, used with the action button. A kill drops one
    // PowerUpDropChance of the time (a boss always), and every PowerUpStreak right answers in a row earn one: about
    // 3-4 a session for an average player who uses them (DungeonPacingTests). Any more and one is nearly always in hand.

    public double PowerUpDropChance { get; set; } = 0.1;
    public int PowerUpStreak { get; set; } = 10;

    /// <summary>The HP a Potion heals.</summary>
    public int PotionHeal { get; set; } = 50;

    /// <summary>A Fireball multiplies the next right answer's damage by this.</summary>
    public double FireballMultiplier { get; set; } = 3;

    /// <summary>How long a Freeze stops the monster's hourglass.</summary>
    public double FreezeSeconds { get; set; } = 10;

    /// <summary>How long a Fog Bomb blurs the rival's answers.</summary>
    public double FogBombSeconds { get; set; } = 3;

    /// <summary>A Shuffle Hex swaps the rival's answers once their question has been up this long (they've started reading it).</summary>
    public double ShuffleHexAfterSeconds { get; set; } = 1.5;

    /// <summary>The time a Time Crystal adds to the clock.</summary>
    public double TimeCrystalSeconds { get; set; } = 20;

    /// <summary>
    /// A Mirror Shield bounces the monster's blow back: the monster takes this share of what the blow would have done
    /// (before the adventurer's class share; a boss's charged blow counts in full). It never takes the monster's last HP.
    /// </summary>
    public double MirrorShare { get; set; } = 1;

    /// <summary>Lucky Dice: how often the roll comes up good (the hit does <see cref="LuckyDiceMultiplier"/> times the damage; otherwise none).</summary>
    public double LuckyDiceChance { get; set; } = 0.5;

    public double LuckyDiceMultiplier { get; set; } = 2;

    /// <summary>What monsters with an affix do (Speedy, Armored, Vampiric). Which have one is content: config/dungeon.json. Bound from "Game:Dungeon:Affixes".</summary>
    public AffixSettings Affixes { get; set; } = new();

    /// <summary>
    /// Hero photos: the station's camera puts your face on your hero during the intro. Off for a venue without
    /// station cameras, or one that doesn't want photos.
    /// </summary>
    public bool HeroPhotos { get; set; } = true;

    /// <summary>
    /// True: every player's photo is taken unless they press the action button to say no (they see the camera
    /// and the countdown first). False: only players who press it to say yes get one. Some venues and regions
    /// need the second (ask first), especially where children play.
    /// </summary>
    public bool PhotoByDefault { get; set; } = true;

    /// <summary>The "3, 2, 1" before the station takes a hero photo.</summary>
    public double PhotoCountdownSeconds { get; set; } = 3;

    public DungeonSettings Copy()
    {
        var copy = (DungeonSettings)MemberwiseClone();
        copy.Classes = Classes.Copy(); // its own, so changing one match's numbers never changes another's
        copy.Rewards = Rewards.Copy();
        copy.Minigames = Minigames.Copy();
        copy.Querie = Querie.Copy();
        copy.Affixes = Affixes.Copy();
        return copy;
    }
}
