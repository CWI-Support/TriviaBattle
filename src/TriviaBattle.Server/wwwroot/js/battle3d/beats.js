// The battle beats in 3D: what the hero, the monster, the effects and the camera do at each moment of a
// beat. showBeat is called every frame with ms = how long ago the beat started (server clock), and works
// the whole frame out from that alone, so it can be jumped into at any point (a redraw, a late frame,
// /dev/battle3d?at=) and always shows the same thing.
//
// The moments match css/dungeon-battle.css (the table at its top), which times the words, the damage
// number, the flash and the HP bar laid over this scene in HTML. Change both together:
//   hit     0 the knight dashes in, 190 the blade lands (the server's sound plays at 0: the blow lands early)
//   kill    the hit, then 720 the monster goes down, 1000 it bursts into smoke and gold as SLAIN! slams in
//   floor / boss   the kill; the HTML curtain covers the scene from 1280-1330. The boss beat (5 s) then lifts it at
//           2900 and the boss leaps in (showBossEntrance, below)
//   hurt    0 the monster lunges, 240 it strikes; the knight reels
//   downed  the hurt, then 640 the knight falls (and stays down)
//   enter   the opening, after the intro's countdown (4.3 s): 200-1100 the hero runs into an empty room from off the
//           left, hops into its spot and lands at 1450; 1900-3300 it runs on to the first room, which comes in with
//           its monsters like the walk below (showOpening, below)
// The hero classes' moments, on the same clock:
//   splash  (Wizard) 70 a spell leaves the hero for each waiting monster, 190 it lands with the blow: they
//           flinch; one it killed goes down at 720 and bursts at 1000, with the one in front
//   kill in a pack   1250-1750 the next monster steps up to the front (it's there before the beat ends)
//   walk    a kill emptying the room (beat.walks; the room beat is 3 s): the kill, then 1150-2550 the hero runs on
//           to the next room: the corridor scrolls past by one stretch (ROOM_LENGTH) and the next room's monsters
//           come in with it, standing where they'll fight (battle3d.js moves them; walkAt here says how far along),
//           so the question comes back with the new fight already there
//   watched kill  (a teammate's blow, beat.watching: js/battle3d/others.js draws their hero striking) the kill as
//           usual, but your knight stays home and cheers from 1050
//   poison  (Healer) 190 a green puff as the stack lands; the bubbles and the tint grow with the stacks
//   poison kill  (the poison finished it between answers: no blow) it chokes; 720 down, 1000 bursts into green smoke
//   heal    (Healer) 300 the heal sparkles on whoever it healed (you, or a teammate in your room)
//   patron  (Warlock) 420 the patron's price: purple drained out of the hero (on a hit or a hurt)
//   tank    a hurt takes the blow on the shield (its block clip) instead of reeling
//   combo   (Pugilist) bigger with each answer in the streak; from 3 the combo swing and a second cut at 240
// A boss's charge (css/dungeon-battle.css has the same moments):
//   charged   a miss at full charge (a hurt or downed beat): 0 the boss winds up burning red and leaps, 240 it
//             slams down (a longer hit-stop, dust, a bigger shockwave and shake, 620 a second shake); the
//             knight is thrown further back
//   staggered a right answer at full charge (a hit or a kill): 190 the blow lands big; the boss stumbles back
//             and sways (to ~1350), dazed stars circling its head 420-1370
//   While a question is up (showIdle) a boss glows and crackles with its charge, more with each step, and
//   burns red, trembling, at full charge.
// Power-ups and affixes:
//   mirrored  a Mirror Shield (a hurt beat, blocked): the blow glances off the shield, then 420 (HURT_IMPACT +
//             MIRROR_BOUNCE) it bounces back into the monster: it's thrown back, flashing ice blue
//   drained   a Vampiric monster's blow (a hurt beat): from the impact it pulses blood red, drinking it
//   dice      Lucky Dice: good, the blow is a big one; bad (snake eyes), it whiffs: barely a flinch, no sparks
//   armored   a slow answer on an Armored monster: the blow glances off (a small flinch, a shower of sparks)
//   A monster with an affix glows its colour, faintly, all the time (affixGlow), under any stronger tint.
//
// Hit-stop: on impact everything but the camera shake freezes for a moment (60-110 ms). It's the cheapest
// way to make a blow feel heavy. The freeze is built into the timeline (see stopped()), so it seeks too.
// Only the blow itself runs on the stopped clock; the later moments (the kill, the fall) stay on the
// beat's own clock, in step with the HTML laid over them.

export const HIT_IMPACT = 190;
export const HURT_IMPACT = 240;
const KILL_FALLS = 720;
const KILL_BURSTS = 1000;
const DOWNED_FALLS = 640;
const CHEER_FROM = 1050;
const DOWNED_SLIDE = 0.9;  // how far in the knight lies when he's down (he falls backwards, out of the picture)
const BOLT_LEAVES = 70;    // a Wizard's splash: the spells leave the hero (and land at HIT_IMPACT)
const STEP_FROM = 1250;    // a kill in a pack: the next monster steps up to the front,
const STEP_TO = 1750;      // and is there before the beat fades (kill beats are 2 s)
export const WALK_FROM = 1150;   // a kill that emptied the room: the hero runs on to the next room,
const WALK_TO = 2550;            // and is there before the beat fades (room beats are 3 s)
export const HEAL_AT = 300;       // a Healer's heal sparkles on whoever it healed
const PATRON_AT = 420;     // a Warlock's slow answer: the patron takes its price
const COMBO_CROSS = 240;   // a Pugilist's combo of 3 or more: the second cut
const POISON_GREEN = 0x4dff6a;
const PATRON_PURPLE = 0xa040ff;
const CHARGE_ORANGE = 0xff7a1a;   // a boss building its charge
const CHARGE_RED = 0xff1a10;      // at full charge, and its charged blow
const CHARGED_SECOND_SHAKE = 620; // the charged blow's aftershock (the CSS shakes again then too)
const DAZE_FROM = 420;            // a stagger: the dazed stars appear (effects.js's Daze lasts 0.95 s: to ~1370)
const STUMBLE_BACK = 0.8;         // how far a staggered boss stumbles back (world units)
export const MIRROR_BOUNCE = 180; // after the claws land, a Mirror Shield's bounce hits the monster (RoomSoundService.MirrorBounce)
const MIRROR_BLUE = 0xb8e6ff;
const VAMPIRE_RED = 0xd0152f;     // a Vampiric monster drinking
// A monster's affix, glowing faintly on it (the colours of its badge: css/dungeon.css's --dg-affix-*).
const AFFIX_COLOURS = { Speedy: 0xffe23a, Armored: 0xc9d6e3, Vampiric: 0xff4a63 };

/**
 * One frame of a beat. beat = { kind, hurt, crit, combo, comboCount, partyCombo, fireball, blocked, tank,
 * stepUp, poisoned, patronPrice, healedYou, seed } (battle3d.js's beatInfo).
 * cast = { hero, foe, fx, stage, homes: { hero, foe } (x), front: { x, z } (the monster in front's spot),
 * pack (the waiting monsters, js/battle3d/pack.js, each with what the splash did to it), foePoison (the
 * stacks on the monster in front), seconds (for idle loops) }.
 * Returns how the camera should lean: { zoom (1 = normal, less = closer), focus (x shift) }.
 * beat.charged: a boss's full-charge blow (on a hurt); beat.staggered: a right answer at its full charge.
 */
export function showBeat(beat, ms, cast) {
    cast.fx.hideAll();
    const lean = beat.hurt ? monsterStrikes(beat, ms, cast) : beat.byPoison ? poisonKills(beat, ms, cast) : heroStrikes(beat, ms, cast);
    showPack(cast, beat, ms);
    showPatron(beat, ms, cast);
    return lean;
}

/**
 * Between beats (or while a question is up): both stand at home, breathing, the pack waiting behind.
 * foeFlinch (0..1): a teammate's blow landing on the monster (js/battle3d/others.js), so it flashes and
 * rocks back. heroHealMs: how long ago a teammate's heal landed on you (null: none). charge: a boss's charge
 * for your question now ({ level 0..1, full }, battle3d.js's chargeOf), or null: it glows and crackles with it.
 */
export function showIdle(cast, { heroDown, foeEntranceMs = null, foeFlinch = 0, heroHealMs = null, charge = null, windUp = null }) {
    const { hero, foe, fx, stage, homes, seconds } = cast;
    fx.hideAll();
    stage.shake.set(0, 0);

    // Downed: the knight stays on the floor until they're back up. Standing, it's ready on its toes (heroReady).
    hero.apply(heroDown && hero.spec.death
        ? { x: homes.hero + DOWNED_SLIDE, clip: hero.spec.death, time: 99 }
        : { x: homes.hero, ...heroReady(hero, seconds) });
    if (heroHealMs !== null) fx.showHeal(hero.chest(), heroHealMs / 1000);

    // A new monster, the first time you see it: its entrance, the camera pushing in from a little wide meanwhile.
    if (foeEntranceMs !== null && foeEntranceMs < entranceLength(foe)) {
        const lean = showEntrance(foe, foeEntranceMs, cast);
        showPack(cast, null, 0);
        return { ...lean, zoom: lean.zoom * (1 + ENTRANCE_PULL * (1 - easeOut(foeEntranceMs / ENTRANCE_PUSH_MS))) };
    }

    // The hourglass's last seconds: it winds up for its attack (and doesn't fidget meanwhile).
    if (windUp !== null) {
        const lean = showWindUp(foe, windUp, cast, charge);
        showPack(cast, null, 0);
        return lean;
    }

    // At full charge the boss trembles, as if it can barely hold the blow in (and doesn't fidget: it's all coiled up).
    const tremble = charge?.full ? 0.025 * Math.sin(seconds * 70) : 0;
    const idle = { clip: foe.spec.idle, time: seconds + 0.37 };
    const fidget = charge?.full || foeFlinch ? null : fidgetOf(foe, seconds, idle);
    foe.apply({
        x: homes.foe + 0.3 * foeFlinch + tremble, tilt: -0.15 * foeFlinch + (fidget?.tilt || 0), flash: foeFlinch, flashColor: 0xffffff,
        lift: fidget?.lift || 0, squash: fidget?.squash || 0,
        ...strongerGlow(foeGlow(cast.foePoison, cast.foeAffix, seconds), chargeGlow(charge, seconds)),
        ...(fidget?.pose || idle),
    });
    fx.showPoison(0, foe, seconds, cast.foePoison);
    if (charge) fx.showCharge(foe, seconds, charge.level, charge.full);
    showPack(cast, null, 0);
    return { zoom: 1, focus: 0 };
}

/**
 * The hourglass's last seconds (p: 0 as they start, 1 as it runs out; css/dungeon-encounter.css's is-counting has
 * the same moments): the monster draws back into the start of its attack, rears up, trembles harder and harder and
 * burns red, pulsing faster, while the camera creeps in. The attack itself is the hurt beat that follows.
 */
function showWindUp(foe, p, { fx, seconds, homes, foePoison, foeAffix }, charge) {
    const attack = foe.spec.attack;
    const idle = { clip: foe.spec.idle, time: seconds + 0.37 };
    // The first part of its attack clip, up to a little short of the blow, played slowly over the countdown.
    const pose = attack && foe.has(attack.clip)
        ? { clip: attack.clip, time: attack.contact * 0.55 * easeInOut(p), from: idle, fade: Math.min(1, p * 4) }
        : idle;
    const tremble = (0.012 + 0.05 * p * p) * Math.sin(seconds * (50 + 40 * p));
    // Red, throbbing faster as the end nears (the pulse speeds up from about 2 to 8 a second).
    const throb = 0.5 + 0.5 * Math.sin(seconds * Math.PI * 2 * (2 + 6 * p));
    const glow = { glow: (0.04 + 0.22 * p) * (0.5 + 0.5 * throb), glowColor: CHARGE_RED };
    foe.apply({
        x: homes.foe + tremble, squash: -0.07 * easeInOut(p), lift: 0.06 * easeInOut(p),
        ...strongerGlow(foeGlow(foePoison, foeAffix, seconds), strongerGlow(chargeGlow(charge, seconds), glow)),
        ...pose,
    });
    fx.showPoison(0, foe, seconds, foePoison);
    if (charge) fx.showCharge(foe, seconds, charge.level, charge.full);
    return { zoom: 1 - 0.08 * easeInOut(p), focus: 0 };
}

/**
 * The hero waiting for the question, never quite still: its idle, bobbing gently on its toes and swaying its weight
 * from side to side (two slow loops that don't line up), with a little hop now and then (fidgetOf, on its own
 * moment of the cycle). All from the clock, so a redraw carries straight on. Returns the pose.
 */
function heroReady(hero, seconds) {
    const idle = { clip: hero.spec.idle, time: seconds };
    const bob = 0.035 * (0.5 - 0.5 * Math.cos(seconds * Math.PI * 2 * 0.85));
    const sway = 0.03 * Math.sin(seconds * Math.PI * 2 * 0.37);
    const hop = fidgetOf(hero, seconds, idle);
    return {
        lift: bob + (hop?.lift || 0),
        squash: (hop?.squash || 0) - 0.02 * bob / 0.035,
        tilt: sway + (hop?.tilt || 0),
        ...(hop?.pose || idle),
    };
}

// ---------------------------------------------------------------- Fidgets

// Between questions a monster fidgets now and then, so the question's shot is never a still picture: its spec.fidget
// clip (models.js), or without one a little hop. Every FIDGET_EVERY on the server clock, each monster at its own
// moment of the cycle (from its key), so a redraw never restarts one and two monsters don't move together.
const FIDGET_EVERY = 7000;
const HOP_MS = 520;
const FIDGET_BLEND = 150;

/** The fidget at this moment: { pose, lift, squash, tilt } to lay over the idle, or null between them. */
function fidgetOf(actor, seconds, idle) {
    const offset = [...(actor.key || '')].reduce((sum, ch) => sum * 31 + ch.charCodeAt(0), 7) % FIDGET_EVERY;
    const ms = (((seconds * 1000 + offset) % FIDGET_EVERY) + FIDGET_EVERY) % FIDGET_EVERY;
    const clip = actor.spec.fidget;
    if (clip && actor.has(clip)) {
        const length = actor.duration(clip) * 1000;
        if (ms >= length) return null;
        const fade = Math.min(1, ms / FIDGET_BLEND, (length - ms) / FIDGET_BLEND);
        return { pose: { clip, time: ms / 1000, from: idle, fade } };
    }
    if (ms >= HOP_MS) return null;
    // A hop: up and down (a quarter of a unit), landing with a little squash, leaning in as it goes up.
    const p = ms / HOP_MS;
    const air = Math.sin(Math.PI * Math.min(1, p / 0.7));
    const landed = ms - HOP_MS * 0.7;
    return {
        lift: p < 0.7 ? 0.25 * air : 0,
        squash: landed > 0 ? 0.18 * Math.exp(-landed / 70) * Math.cos(landed / 30) : -0.06 * air,
        tilt: 0.08 * air,
    };
}

// ---------------------------------------------------------------- Entrances

// A monster's entrance (spec.entrance in models.js), the first time you see it: after a curtain, the reward cards or
// a mini game hid the moment it was swapped in, it comes on as the question does, rather than already standing there.
const ENTRANCE_PULL = 0.3;       // the question's camera starts this much further back...
const ENTRANCE_PUSH_MS = 800;    // ...and pushes in over this long
const RUN_MS = 850;              // 'run': from the right to its spot
const RUN_FROM = 3.5;            //        how far right it starts (out of the question's shot)
const SWOOP_MS = 800;            // 'swoop': down into its spot
const DROP_MS = 600;             // no entrance: it drops in from above
const LEAP_MS = 450;             // 'leap': in the air, from high on the right...
const LEAP_FROM = 4;
const LEAP_HEIGHT = 3;
const LAND_MS = 400;             // ...then the landing, then the taunt
const SETTLE_MS = 200;           // a clip blending back into the idle at the end

// A boss's entrance in the boss beat (5 s: the kill before its room). css/dungeon-battle.css and css/battle3d.css time
// the HTML (the curtain, its nameplate) and RoomSoundService the landing's sound to the same moments:
//   1280 the WARNING! curtain covers the kill, 2900 it lifts on the empty room, 3000 the ground rumbles, 3300 the boss
//   leaps in from the right, 3750 it lands: a slam (dust, a shockwave, a big shake, the knight thrown back a step),
//   4150 it taunts, burning red, as its nameplate slams in; the question at 5000. A boss with another entrance (a
//   skeleton climbing out of the ground) starts it so it's there at 3750 too, landing with the same slam (bossEntersAt).
export const BOSS_CURTAIN_LIFTS = 2900;
const BOSS_HIDDEN_FROM = 1400;   // the curtain covers the room by now (1280-1330): a boss's entrance can start under it
const DROP_LANDS_MS = 300;       // no entrance: it drops in, hitting the floor this far in (dropIn)
const BOSS_RUMBLE = 3000;
export const BOSS_LEAPS = 3300;
export const BOSS_LANDS = BOSS_LEAPS + LEAP_MS;   // 3750

/** How long a monster's entrance lasts (ms). */
export function entranceLength(actor) {
    const entrance = actor.spec.entrance;
    switch (entrance?.style) {
        case 'run': return RUN_MS + SETTLE_MS;
        case 'rise': return actor.duration(entrance.clip) * 1000 + SETTLE_MS;
        case 'swoop': return SWOOP_MS;
        case 'leap': return LEAP_MS + LAND_MS + actor.duration(entrance.taunt) * 1000 + SETTLE_MS;
        default: return DROP_MS;
    }
}

/**
 * One frame of a monster's entrance, ms after it started, at its home spot (cast.homes.foe). Poses it and shows the
 * dust and shockwave of a landing. Returns the camera's lean ({ zoom, focus }) and travel: true while it moves
 * sideways, so it faces the way it's going (battle3d.js turns it).
 */
export function showEntrance(actor, ms, { fx, stage, homes, seconds }) {
    const entrance = actor.spec.entrance;
    const idle = { clip: actor.spec.idle, time: seconds + 0.37 };
    const settle = (clip, at) => ({ ...idle, from: { clip, time: at / 1000 }, fade: Math.min(1, (ms - at) / SETTLE_MS) });
    const looped = (clip, at) => (at / 1000) % Math.max(0.001, actor.duration(clip));

    switch (entrance?.style) {
        case 'run': {
            const p = Math.min(1, ms / RUN_MS);
            // It settles from the stride it was on (the clip loops), not the clip's own end: that would pop its legs.
            const pose = ms < RUN_MS ? { clip: entrance.clip, time: looped(entrance.clip, ms) }
                : { ...idle, from: { clip: entrance.clip, time: looped(entrance.clip, RUN_MS) }, fade: Math.min(1, (ms - RUN_MS) / SETTLE_MS) };
            actor.apply({ x: homes.foe + RUN_FROM * (1 - easeOut(p)), ...pose });
            return { zoom: 1, focus: 0, travel: ms < RUN_MS - 150 };
        }
        case 'rise': {
            const riseMs = actor.duration(entrance.clip) * 1000;
            actor.apply({ x: homes.foe, ...(ms < riseMs ? { clip: entrance.clip, time: ms / 1000 } : settle(entrance.clip, riseMs)) });
            const feet = actor.chest();
            feet.y = 0.2;
            fx.showSlamDust(feet, ms / 1000, 7);  // the ground breaking as it climbs out
            return { zoom: 1, focus: 0, travel: false };
        }
        case 'swoop': {
            const p = easeOut(ms / SWOOP_MS);
            actor.apply({ x: homes.foe + 2 * (1 - p), lift: 3 * (1 - p), ...idle });
            return { zoom: 1, focus: 0, travel: ms < SWOOP_MS * 0.7 };
        }
        case 'leap':
            return showLeap(actor, ms, { fx, stage, homes, seconds }, idle, settle);
        default: {
            const { lift, squash } = dropIn(ms);
            actor.apply({ x: homes.foe, lift, squash, ...idle });
            return { zoom: 1, focus: 0, travel: false };
        }
    }
}

/** A boss's leap: high in from the right, a slam on landing, then its taunt, burning red. */
function showLeap(actor, ms, { fx, stage, homes }, idle, settle) {
    const { air, land, taunt } = actor.spec.entrance;
    const t = ms - LEAP_MS;           // since it landed
    const tt = t - LAND_MS;           // since the taunt began
    const tauntMs = actor.duration(taunt) * 1000;
    let pose, x = homes.foe, lift = 0, squash = 0;
    if (t < 0) {
        const p = ms / LEAP_MS;
        x = homes.foe + LEAP_FROM * (1 - p);
        lift = LEAP_HEIGHT * Math.sin(Math.PI * (0.5 + 0.5 * p));  // coming down ever faster
        pose = { clip: air, time: ms / 1000 };
    } else {
        squash = 0.32 * Math.exp(-t / 110) * Math.cos(t / 40);
        if (tt < 0) pose = { clip: land, time: t / 1000 };
        else if (tt < tauntMs) pose = { clip: taunt, time: tt / 1000, from: { clip: land, time: LAND_MS / 1000 }, fade: Math.min(1, tt / 120) };
        else pose = settle(taunt, LEAP_MS + LAND_MS + tauntMs);
    }
    actor.apply({ x, lift, squash, glow: tt >= 0 ? 0.28 * Math.sin(Math.PI * Math.min(1, tt / tauntMs)) : 0, glowColor: CHARGE_RED, ...pose });

    // The landing: dust and a shockwave where it came down, the screen shaking (and again, smaller); the taunt's roar
    // sends out a second ring.
    const feet = actor.chest();
    feet.y = 0.2;
    fx.showSlamDust(feet, t / 1000, 11);
    fx.showShockwave(actor.root.position, (tt >= 0 ? tt : t) / 1000, true, tt >= 0 ? 1.2 : 1.8);
    shake(stage, ms, jolt(t, 0.32) + jolt(t - 380, 0.12));
    const zoom = 1 - 0.12 * punch(t, 700) - 0.04 * (tt >= 0 ? easeInOut(Math.min(1, tt / 300)) : 0);
    return { zoom, focus: tt >= 0 ? 0.2 * easeInOut(Math.min(1, tt / 300)) : 0, travel: t < 0 };
}

/**
 * The boss beat after its curtain lifts (BOSS_CURTAIN_LIFTS on): the knight squares up in the empty room, the ground
 * rumbles, and the boss (boss: its actor, already in the scene; null until it leaps) makes its entrance, throwing the
 * knight back a step as it lands. Called after showBeat, over the kill's last moments. Returns the camera's lean.
 */
export function showBossEntrance(ms, boss, cast, lean) {
    if (ms < BOSS_CURTAIN_LIFTS) return lean;
    const { hero, stage, homes, seconds } = cast;
    const t = ms - BOSS_LANDS;
    const heroIdle = { clip: hero.spec.idle, time: seconds };
    const reel = hero.spec.hurt;
    const reelMs = hero.duration(reel) * 1000;
    let heroPose = heroIdle;
    if (hero.has(reel) && t >= 0 && t < reelMs) heroPose = { clip: reel, time: t / 1000, from: heroIdle, fade: Math.min(1, t / 60) };
    else if (hero.has(reel) && t >= reelMs) heroPose = { ...heroIdle, from: { clip: reel, time: reelMs / 1000 }, fade: Math.min(1, (t - reelMs) / 200) };
    hero.apply({ x: homes.hero - 0.35 * kick(t, 80, 600), lift: 0, ...heroPose });

    // The rumble before it gets there: the room trembling, more and more.
    const rumble = () => shake(stage, ms, ms >= BOSS_RUMBLE ? 0.035 * Math.min(1, (ms - BOSS_RUMBLE) / 300) : 0);
    if (!boss || ms < bossEntersAt(boss)) {
        rumble();
        return { zoom: 1, focus: 0, travel: false };
    }
    const shown = showEntrance(boss, ms - bossEntersAt(boss), cast);
    if (boss.spec.entrance?.style === 'leap') return shown; // its landing is its own slam
    // Any other entrance (a skeleton climbing out of the ground...) gets to its spot as the room hears the slam, and
    // lands with the same impact: dust, a shockwave, the screen jolting.
    if (t < 0) {
        rumble();
        return shown;
    }
    const feet = boss.chest();
    feet.y = 0.2;
    cast.fx.showSlamDust(feet, t / 1000, 11);
    cast.fx.showShockwave(boss.root.position, t / 1000, true, 1.8);
    shake(stage, ms, jolt(t, 0.32) + jolt(t - 380, 0.12));
    return { ...shown, zoom: shown.zoom * (1 - 0.12 * punch(t, 700)) };
}

/** How long a monster's entrance takes to get it to its spot (ms): a leap's flight, a run, a climb out of the ground... */
function arrivalMs(actor) {
    const entrance = actor.spec.entrance;
    switch (entrance?.style) {
        case 'leap': return LEAP_MS;
        case 'run': return RUN_MS;
        case 'rise': return actor.duration(entrance.clip) * 1000;
        case 'swoop': return SWOOP_MS;
        default: return DROP_LANDS_MS;
    }
}

/**
 * When a boss starts its entrance in the boss beat, so it gets to its spot at BOSS_LANDS (the slam's sound on the
 * server: RoomSoundService): a leap at BOSS_LEAPS, a longer entrance earlier (a skeleton's climb starts under the
 * WARNING! curtain, already half out of the ground as it lifts), never before the curtain covers the room.
 */
export function bossEntersAt(actor) {
    return Math.max(BOSS_HIDDEN_FROM, BOSS_LANDS - arrivalMs(actor));
}

// ---------------------------------------------------------------- The opening

// The opening (beat 'enter', 4.3 s after the intro's countdown: DungeonSettings.OpeningBeatSeconds; css/dungeon-battle.css
// times the HTML over it to the same moments), in two moves: the heroes come in, then they go to the first monster.
// 0-700 the dark lifts on an empty stretch of corridor, the camera pushing in from wide meanwhile; 200-1100 the hero
// runs in from off the left, then 1100-1450 hops the last stretch into its spot and lands ready; 900 FLOOR 1 and the
// depth's name; 1900-3300 it runs on to the first room, the walk to the next room's moves (the corridor scrolls past
// by one stretch, ROOM_LENGTH, and the first room's monsters come in with it, standing where they'll fight:
// battle3d.js moves them, openingWalkAt says how far along); 3250 FIGHT!; the question at 4300.
const OPENING_RUN_FROM = 200;
const OPENING_HOP_FROM = 1100;
const OPENING_LANDS = 1450;
const OPENING_WALK_FROM = 1900;
const OPENING_WALK_TO = 3300;
const OPENING_FROM_X = 4.2;    // how far left of their spot heroes start (out of the shot)
const OPENING_HOP_X = 0.9;     // the hop's share of that, at the end
const OPENING_HOP_HEIGHT = 0.55;
const OPENING_PULL = 0.35;     // the camera starts this much further back...
const OPENING_PUSH_MS = 1800;  // ...and pushes in over this long

/**
 * A hero in the opening (yours, or a teammate's in js/battle3d/others.js), ms into it: { dx (how far left of their
 * spot), lift, squash, pose }. The run clip while running and in the air, blending into the idle as they land, then
 * running on the spot again for the walk to the first room (walkPose).
 */
export function openingPose(spec, ms, idle) {
    const runFor = OPENING_HOP_FROM - OPENING_RUN_FROM;
    const run = spec.run ? { clip: spec.run, time: Math.max(0, ms - OPENING_RUN_FROM) / 1000 } : idle;
    if (ms < OPENING_HOP_FROM) {
        const p = Math.max(0, (ms - OPENING_RUN_FROM) / runFor);
        // Full speed from the start (it comes from off the screen), slowing a little as it reaches the hop.
        return { dx: -OPENING_FROM_X + (OPENING_FROM_X - OPENING_HOP_X) * (p * (1.3 - 0.3 * p)), lift: 0, squash: 0, pose: run };
    }
    if (ms < OPENING_LANDS) {
        const p = (ms - OPENING_HOP_FROM) / (OPENING_LANDS - OPENING_HOP_FROM);
        return { dx: -OPENING_HOP_X * (1 - p), lift: OPENING_HOP_HEIGHT * Math.sin(Math.PI * p), squash: -0.08 * Math.sin(Math.PI * p), pose: run };
    }
    const landed = ms - OPENING_LANDS;
    const walking = walkPose(spec, ms, idle, OPENING_WALK_FROM, OPENING_WALK_TO);
    return {
        dx: 0, lift: 0,
        squash: 0.22 * Math.exp(-landed / 90) * Math.cos(landed / 45),
        pose: walking ?? (spec.run && landed < 250 ? { ...idle, from: run, fade: landed / 250 } : idle),
    };
}

/**
 * One frame of the opening: the hero runs and hops in, then runs on to the first room. The first room's monsters
 * (the one in front, foe, null while it's still loading, and the pack behind it) only stand in their spots here:
 * battle3d.js keeps them a stretch of corridor away until the walk brings them in. Returns the camera's lean.
 */
export function showOpening(ms, cast) {
    const { hero, foe, fx, stage, homes, seconds } = cast;
    fx.hideAll();
    stage.shake.set(0, 0);
    const { dx, lift, squash, pose } = openingPose(hero.spec, ms, { clip: hero.spec.idle, time: seconds });
    hero.apply({ x: homes.hero + dx, lift, squash, ...pose });
    // A little dust as the hero lands.
    const feet = hero.chest();
    feet.y = 0.2;
    fx.showSlamDust(feet, (ms - OPENING_LANDS) / 1000, 5);
    if (foe) showWalkIn(foe, cast);
    showPack(cast, null, 0);
    return { zoom: 1 + OPENING_PULL * (1 - easeInOut(Math.min(1, ms / OPENING_PUSH_MS))), focus: 0 };
}

/**
 * How far along the walk to the next room is at this moment of the beat: 0 until it starts, then eased up to 1
 * (there). The corridor has scrolled ROOM_LENGTH times this, and the next room is that much nearer. The opening's
 * walk to the first room has its own moments (openingWalkAt).
 */
export function walkAt(ms, from = WALK_FROM, to = WALK_TO) {
    return easeInOut(Math.min(1, Math.max(0, (ms - from) / (to - from))));
}

/** How far along the opening's walk to the first room is (walkAt, on the opening's moments). */
export function openingWalkAt(ms) {
    return walkAt(ms, OPENING_WALK_FROM, OPENING_WALK_TO);
}

/** The next room's first monster during the walk: standing in its spot, idling (battle3d.js slides it in with the room). */
export function showWalkIn(actor, { homes, seconds }) {
    actor.apply({ x: homes.foe, clip: actor.spec.idle, time: seconds + 0.37 });
}

/**
 * A hero's pose on the walk (yours, or a teammate's in js/battle3d/others.js): blending into the run as it starts,
 * running in place while the corridor scrolls, and back into the idle as they get there. Null when it isn't on.
 * from/to: when the walk starts and gets there (the opening's walk to the first room has its own).
 */
export function walkPose(spec, ms, idle, from = WALK_FROM, to = WALK_TO) {
    if (!spec.run || ms < from - 120 || ms > to + 250) return null;
    const run = { clip: spec.run, time: (ms - from) / 1000 };
    if (ms < from + 80) return { ...run, from: idle, fade: (ms - (from - 120)) / 200 };
    if (ms < to) return run;
    return { ...idle, from: run, fade: (ms - to) / 250 };
}

/** A monster arriving: it falls from above and lands with a squash. ms: since it arrived (null: it was just there). */
function dropIn(ms) {
    let lift = 0, squash = 0;
    if (ms !== null && ms < 600) {
        const fall = Math.min(1, ms / 300);
        lift = 4 * (1 - fall) * (1 - fall);
        const landed = ms - 300;
        if (landed > 0) squash = 0.3 * Math.exp(-landed / 90) * Math.cos(landed / 45);
    }
    return { lift, squash };
}

/**
 * A boss's charge glowing on it while a question is up: a faint orange that grows with each step, then at
 * full charge a strong red, pulsing fast (on the server clock, like the idle loops).
 */
function chargeGlow(charge, seconds) {
    if (!charge) return {};
    if (charge.full) return { glow: 0.55 + 0.25 * Math.sin(seconds * 9), glowColor: CHARGE_RED };
    return { glow: (0.06 + 0.2 * charge.level) * (0.85 + 0.15 * Math.sin(seconds * 5)), glowColor: CHARGE_ORANGE };
}

/** Of two tints (poison's, a boss's charge), the stronger: a model can only glow one colour. */
function strongerGlow(a, b) {
    return (a.glow || 0) >= (b.glow || 0) ? a : b;
}

/** Poison's green tint: stronger with more stacks, gently pulsing (on the server clock, like the idle loops). */
function poisonGlow(stacks, seconds) {
    if (!stacks) return {};
    return { glow: Math.min(0.55, 0.15 + 0.08 * stacks) * (0.8 + 0.2 * Math.sin(seconds * 4)), glowColor: POISON_GREEN };
}

/** An affix's tint: faint, slowly breathing, so the monster reads as different without looking poisoned or charged. */
function affixGlow(affix, seconds) {
    const colour = AFFIX_COLOURS[affix];
    if (!colour) return {};
    return { glow: 0.16 + 0.07 * Math.sin(seconds * 2.6), glowColor: colour };
}

/** The monster in front's own tint, between beats and in them: its poison, or (fainter) its affix. */
function foeGlow(stacks, affix, seconds) {
    return strongerGlow(poisonGlow(stacks, seconds), affixGlow(affix, seconds));
}

/**
 * The monsters waiting in the room. beat null: between beats, they idle (dropping in when they've just
 * arrived). In a beat: a Wizard's splash reaches each at the impact (and kills the ones it says), and after
 * a kill in a pack the next one steps up to the front, so it's standing there when the beat ends.
 */
function showPack(cast, beat, ms) {
    const { hero, fx, pack, front, seconds } = cast;
    const now = seconds * 1000;
    const a = beat && !beat.hurt ? stopped(ms, HIT_IMPACT, hitStop(beat)) : ms;
    const t = a - HIT_IMPACT;
    for (const member of pack) {
        const { actor, base, slot, want } = member;
        const idle = { clip: actor.spec.idle, time: seconds + 0.6 * slot + 0.2 };  // not breathing in step with the others
        let x = base.x, z = base.z, scale = base.scale, flash = 0, tilt = 0, squash = 0, pose = idle;
        const { lift, squash: landing } = dropIn(member.arrivedAt === null ? null : now - member.arrivedAt);
        squash = landing;

        const splash = beat && !beat.hurt ? want.splash : null;
        if (splash) {
            const at = chestOf(actor, scale, x, z);
            fx.showBolt(slot, hero.chest(), at, (a - BOLT_LEAVES) / (HIT_IMPACT - BOLT_LEAVES));
            if (t >= 0) {
                x += 0.35 * kick(t, 60, 480);
                flash = pulse(t, 220);
                tilt = -0.15 * Math.exp(-t / 260) * Math.cos(t / 90);
                const hurt = actor.spec.hurt;
                const hurtMs = actor.duration(hurt) * 1000;
                if (!actor.has(hurt)) squash = 0.25 * Math.exp(-t / 140) * Math.cos(t / 40);
                else if (t < hurtMs) pose = { clip: hurt, time: t / 1000, from: idle, fade: Math.min(1, t / 60) };
                else pose = { ...idle, from: { clip: hurt, time: hurtMs / 1000 }, fade: Math.min(1, (t - hurtMs) / 200) };
                fx.showSpellHit(slot, at, t / 1000, beat.seed + slot);
            }
            if (splash.killed && ms >= KILL_FALLS) {
                const d = ms - KILL_FALLS;
                if (actor.has(actor.spec.death)) pose = { clip: actor.spec.death, time: d / 1000, from: idle, fade: Math.min(1, d / 100) };
                else tilt = -0.6 * Math.min(1, d / 220);
                flash = Math.max(flash, pulse(d, 220));
                if (ms >= KILL_BURSTS) {
                    const b = ms - KILL_BURSTS;
                    scale *= b < 60 ? 1 + 0.3 * (b / 60) : Math.max(0, 1.3 * (1 - (b - 60) / 100));  // swells, then pops
                    fx.showPackDeath(slot, at, b / 1000, beat.seed + 3 + slot);
                }
            }
        }

        // The next one steps up to where the one in front stood.
        if (beat && beat.stepUp === slot && ms >= STEP_FROM) {
            const p = easeInOut((ms - STEP_FROM) / (STEP_TO - STEP_FROM));
            x = mix(x, front.x, p);
            z = mix(z, front.z, p);
            scale = mix(scale, 1, p);
        }

        actor.root.position.z = z;
        actor.apply({ x, lift, tilt, squash, scale, visible: scale > 0.01, flash, flashColor: 0xbfe8ff, ...poisonGlow(want.poison, seconds), ...pose });
        fx.showPoison(slot + 1, actor, seconds, want.poison);
        member.drawn = { x, z, scale };
    }
}

/** A Warlock's slow answer: the patron drains its price out of the hero, a purple glow and wisps rising off him. */
function showPatron(beat, ms, { hero, fx }) {
    if (!beat.patronPrice) return;
    const d = ms - PATRON_AT;
    if (d < 0) return;
    fx.showDrain(hero.chest(), d / 1000, beat.seed + 9);
}

/** The patron's purple on the hero (0..1): up quickly, then fading. */
function patronGlow(beat, ms) {
    if (!beat.patronPrice) return {};
    const d = ms - PATRON_AT;
    if (d < 0 || d > 800) return {};
    return { glow: 0.75 * (d < 100 ? d / 100 : 1 - (d - 100) / 700), glowColor: PATRON_PURPLE };
}

/** How long the hit-stop holds: longer for a big blow. */
function hitStop(beat) {
    const killed = beat.kind === 'kill' || beat.kind === 'floor' || beat.kind === 'boss';
    if (beat.dice === false) return 30; // snake eyes: nothing to stop for
    return beat.crit || beat.combo || beat.partyCombo || beat.fireball || beat.staggered || beat.dice === true || killed ? 110 : 60;
}

/** Where a hit lands on a waiting monster drawn at this size and place. */
function chestOf(actor, scale, x, z) {
    const height = (actor.spec.height || 2) * scale;
    return actor.chest().set(x, (actor.spec.hover || 0) + height * 0.55, z + 0.3);
}

/**
 * The Healer's poison kills the monster between answers (beat.byPoison): no blow. The knight stands and
 * watches; the monster, glowing green and wreathed in the poison's bubbles, shudders, goes down at the kill's
 * moment and bursts into green smoke, on the same clock as a sword kill (so the HTML's SLAIN! still lands with it).
 */
function poisonKills(beat, ms, { hero, foe, fx, stage, homes, seconds }) {
    const heroIdle = { clip: hero.spec.idle, time: seconds };
    hero.apply({ x: homes.hero, ...((beat.walks && walkPose(hero.spec, ms, heroIdle)) || heroIdle) });

    const foeIdle = { clip: foe.spec.idle, time: seconds + 0.37 };
    let foePose = foeIdle, tilt = 0.06 * Math.sin(ms / 45) * Math.max(0, 1 - ms / KILL_FALLS), scale = 1; // it chokes
    if (ms >= KILL_FALLS) {
        const d = ms - KILL_FALLS;
        if (foe.has(foe.spec.death)) foePose = { clip: foe.spec.death, time: d / 1000, from: foeIdle, fade: Math.min(1, d / 100) };
        else tilt = -0.6 * Math.min(1, d / 220);
        if (ms >= KILL_BURSTS) {
            const b = ms - KILL_BURSTS;
            scale = b < 60 ? 1 + 0.3 * (b / 60) : Math.max(0, 1.3 * (1 - (b - 60) / 100));  // swells, then pops
        }
    }
    foe.apply({ x: homes.foe, tilt, scale, visible: scale > 0.01, flash: 0.5 + 0.5 * Math.sin(ms / 90), flashColor: POISON_GREEN, ...foePose });

    const chest = foe.chest();
    fx.showPoison(0, foe, seconds, 5);  // the bubbles, at their thickest
    fx.showPoisonDeath(chest, (ms - KILL_BURSTS) / 1000, beat.seed);
    shake(stage, ms, jolt(ms - KILL_BURSTS, 0.12));
    return { zoom: 1 - 0.06 * easeInOut(Math.min(1, Math.max(0, ms - KILL_FALLS) / 400)), focus: 0 };
}

function heroStrikes(beat, ms, { hero, foe, fx, stage, homes, seconds, foePoison, foeAffix }) {
    const killed = beat.kind === 'kill' || beat.kind === 'floor' || beat.kind === 'boss';
    const whiff = beat.dice === false;  // snake eyes: the blow comes to nothing
    const big = !whiff && (beat.crit || beat.combo || beat.partyCombo || beat.fireball || beat.staggered || beat.dice === true);
    // A Pugilist's combo grows with the streak: 2 a little bigger, every answer more, up to nearly twice.
    const power = beat.comboCount >= 2 ? Math.min(1.8, 1 + 0.15 * (beat.comboCount - 1)) : 1;
    const bigCombo = beat.comboCount >= 3;
    const a = stopped(ms, HIT_IMPACT, hitStop(beat));
    const t = a - HIT_IMPACT;  // since the blow landed (held still during the hit-stop)
    const heroIdle = { clip: hero.spec.idle, time: seconds };
    const foeIdle = { clip: foe.spec.idle, time: seconds + 0.37 };

    // The knight: dash in, swing so the blade lands on the impact, hold the follow-through, hop back.
    // A big combo leaps in.
    const swing = pickSwing(hero.spec, beat);
    const swingAt = time => ({ clip: swing.clip, time: swing.contact + (time - HIT_IMPACT) / 1000 });
    const strikeX = homes.foe - (foe.width / 2 + 1.1);
    let x = homes.hero, lift = 0;
    if (a < 160) {
        x = mix(homes.hero, strikeX, easeOut(a / 160));
        if (bigCombo) lift = Math.sin(Math.PI * a / 190) * 0.25 * power;
    }
    else if (a < 650) x = strikeX;
    else if (a < 1000) {
        const p = (a - 650) / 350;
        x = mix(strikeX, homes.hero, easeInOut(p));
        lift = Math.sin(Math.PI * p) * 0.6;
    }
    let heroPose;
    if (a < 100) heroPose = { ...swingAt(a), from: heroIdle, fade: a / 100 };
    else if (a < 700) heroPose = swingAt(a);
    else if (!killed || ms < CHEER_FROM || !hero.spec.cheer) heroPose = { ...heroIdle, from: swingAt(700), fade: Math.min(1, (a - 700) / 200) };
    else heroPose = { clip: hero.spec.cheer, time: (ms - CHEER_FROM) / 1000, from: heroIdle, fade: Math.min(1, (ms - CHEER_FROM) / 150) };
    if (beat.watching) {
        // A teammate's blow (their hero strikes, js/battle3d/others.js): yours stays home, and cheers the kill.
        x = homes.hero;
        lift = 0;
        heroPose = ms < CHEER_FROM || !hero.spec.cheer ? heroIdle
            : { clip: hero.spec.cheer, time: (ms - CHEER_FROM) / 1000, from: heroIdle, fade: Math.min(1, (ms - CHEER_FROM) / 150) };
    }
    // The room's empty: on to the next one (the hop back has brought the hero home by then).
    const walking = beat.walks ? walkPose(hero.spec, ms, heroIdle) : null;
    if (walking) heroPose = walking;
    hero.apply({ x, lift, ...patronGlow(beat, ms), ...heroPose });
    if (beat.healedYou) fx.showHeal(hero.chest(), (ms - HEAL_AT) / 1000);

    // The monster: knocked back and wobbling, flashing white. A kill: it goes down, then bursts.
    // Poisoned by this hit: the new stack shows from the impact, with a green puff.
    let foePose = foeIdle, squash = 0, tilt = 0, scale = 1;
    // Staggered: it stumbles well back and sways there, dazed, before it squares up again.
    // Snake eyes barely moves it; an Armored one's armour takes some of the blow.
    const knock = whiff ? 0.1 : beat.armored ? 0.25 : big ? 0.8 : 0.45;
    let foeX = beat.staggered ? homes.foe + STUMBLE_BACK * stumble(t) : homes.foe + knock * power * kick(t, 60, 520);
    const stacks = beat.poisoned && t < 0 ? foePoison - 1 : foePoison;
    if (t >= 0) {
        const hurt = foe.spec.hurt;
        const hurtMs = foe.duration(hurt) * 1000;
        if (!foe.has(hurt)) squash = 0.3 * Math.exp(-t / 140) * Math.cos(t / 40);  // no hurt clip: squash and stretch
        else if (t < hurtMs) foePose = { clip: hurt, time: t / 1000, from: foeIdle, fade: Math.min(1, t / 60) };
        else foePose = { ...foeIdle, from: { clip: hurt, time: hurtMs / 1000 }, fade: Math.min(1, (t - hurtMs) / 200) };
        tilt = beat.staggered ? -0.32 * Math.exp(-t / 650) * Math.sin(t / 110 + 1.2) : -0.2 * Math.exp(-t / 260) * Math.cos(t / 90);
    }
    let flash = (whiff ? 0.25 : 1) * pulse(t, beat.staggered ? 260 : 150);
    if (killed && ms >= KILL_FALLS) {
        const d = ms - KILL_FALLS;
        if (foe.has(foe.spec.death)) foePose = { clip: foe.spec.death, time: d / 1000, from: foeIdle, fade: Math.min(1, d / 100) };
        else tilt = -0.6 * Math.min(1, d / 220);
        flash = Math.max(flash, pulse(d, 220));
        if (ms >= KILL_BURSTS) {
            const b = ms - KILL_BURSTS;
            scale = b < 60 ? 1 + 0.3 * (b / 60) : Math.max(0, 1.3 * (1 - (b - 60) / 100));  // swells, then pops
        }
    }
    foe.apply({ x: foeX, tilt, squash, scale, visible: scale > 0.01, flash, flashColor: 0xffffff, ...foeGlow(stacks, foeAffix, seconds), ...foePose });

    const chest = foe.chest();
    const tiltSlash = beat.seed % 2 ? 0.3 : -0.3;
    fx.showSlash(chest, (a - (HIT_IMPACT - 40)) / 1000, tiltSlash, (big ? 1.35 : whiff ? 0.7 : 1) * power);
    if (bigCombo) fx.showSlash(chest, (a - COMBO_CROSS) / 1000, tiltSlash, 1.35 * power, true);
    if (!whiff) {
        // Glancing off armour: a big shower of sparks, but no shockwave behind it.
        fx.showSparks(chest, t / 1000, beat.seed, big || killed || beat.armored);
        if (!beat.armored || killed) fx.showShockwave(foe.root.position, t / 1000, big || killed, power);
    }
    fx.showPoison(0, foe, seconds, stacks);
    if (beat.poisoned) fx.showPoisonPuff(chest, t / 1000, beat.seed + 5);
    if (killed) fx.showDeath(chest, (ms - KILL_BURSTS) / 1000, beat.seed);
    if (beat.staggered && !killed) fx.showDaze(headOf(foe), (ms - DAZE_FROM) / 1000);

    // The camera: a jolt on the blow (and on the burst), a punch in for a big hit, a lean in for the kill.
    shake(stage, ms, jolt(ms - HIT_IMPACT, (big || killed ? 0.16 : whiff ? 0.02 : 0.07) * power) + (killed ? jolt(ms - KILL_BURSTS, 0.14) : 0));
    let zoom = 1 - (big ? 0.12 : 0.04) * power * punch(ms - HIT_IMPACT, 600);
    if (killed && ms > KILL_FALLS)
        zoom -= 0.06 * easeInOut(Math.min(1, (ms - KILL_FALLS) / 400));
    return { zoom, focus: 0 };
}

function monsterStrikes(beat, ms, { hero, foe, fx, stage, homes, seconds, foePoison, foeAffix }) {
    const charged = beat.charged;  // a boss's full-charge blow: everything about it is heavier
    const a = stopped(ms, HURT_IMPACT, charged ? 130 : 70);
    const t = a - HURT_IMPACT;
    const heroIdle = { clip: hero.spec.idle, time: seconds };
    const foeIdle = { clip: foe.spec.idle, time: seconds + 0.37 };

    // The monster: lunges at the knight, strikes on the impact, looms, backs off home.
    const attack = foe.spec.attack;
    const attackAt = time => (attack ? { clip: attack.clip, time: attack.contact + (time - HURT_IMPACT) / 1000 } : foeIdle);
    const strikeX = homes.hero + (hero.width / 2 + foe.width / 2 + 0.5);
    let foeX = homes.foe, tilt = 0;
    if (a < 200) foeX = mix(homes.foe, strikeX, easeOut(a / 200));
    else if (a < 650) foeX = strikeX;
    else if (a < 1100) foeX = mix(strikeX, homes.foe, easeInOut((a - 650) / 450));
    if (!attack) tilt = 0.35 * pulse(t + 120, 400);  // no attack clip: it throws itself forward
    // A Mirror Shield: the blow bounces back into it a moment after it lands, throwing it back.
    const bounce = beat.mirrored ? t - MIRROR_BOUNCE : -1;
    if (beat.mirrored) {
        foeX += 0.9 * kick(bounce, 60, 600);
        tilt -= 0.3 * pulse(bounce, 500);
    }
    // Charged: it leaps (up and down again by the impact) and lands with a squash, burning red until the
    // blow is spent.
    let lift = 0, squash = 0, glow = {};
    if (charged) {
        if (t < 0) lift = 1.1 * Math.sin(Math.PI * Math.min(1, a / HURT_IMPACT));
        else squash = 0.28 * Math.exp(-t / 110) * Math.cos(t / 40);
        glow = { glow: t < 0 ? 0.5 + 0.4 * (a / HURT_IMPACT) : 0.9 * pulse(t, 450), glowColor: CHARGE_RED };
    }
    if (beat.drained) glow = strongerGlow(glow, { glow: 0.75 * pulse(t, 750), glowColor: VAMPIRE_RED }); // drinking it
    if (beat.mirrored) glow = strongerGlow(glow, { glow: 0.85 * pulse(bounce, 350), glowColor: MIRROR_BLUE });
    let foePose;
    if (a < 100) foePose = { ...attackAt(a), from: foeIdle, fade: a / 100 };
    else if (a < 800) foePose = attackAt(a);
    else foePose = { ...foeIdle, from: attackAt(800), fade: Math.min(1, (a - 800) / 200) };
    foe.apply({
        x: foeX, tilt, lift, squash, flash: beat.mirrored ? pulse(bounce, 220) : 0, flashColor: MIRROR_BLUE,
        ...strongerGlow(foeGlow(foePoison, foeAffix, seconds), glow), ...foePose,
    });
    fx.showPoison(0, foe, seconds, foePoison);
    if (beat.mirrored) {
        fx.showSparks(foe.chest(), bounce / 1000, beat.seed + 3, true);
        fx.showShockwave(foe.root.position, bounce / 1000, false, 1);
    }

    // The knight: reels back, flashing red (or, behind a Shield, takes it on the shield). A Tank takes every
    // hit on the shield (it takes less of it), still flashing red. Downed: falls, and stays down.
    const onShield = (beat.blocked || beat.tank) && hero.has(hero.spec.block);
    const reel = onShield ? hero.spec.block : hero.spec.hurt;
    let heroPose = heroIdle;
    const hurtMs = hero.duration(reel) * 1000;
    if (t >= 0 && t < hurtMs) heroPose = { clip: reel, time: t / 1000, from: heroIdle, fade: Math.min(1, t / 60) };
    else if (t >= hurtMs) heroPose = { ...heroIdle, from: { clip: reel, time: hurtMs / 1000 }, fade: Math.min(1, (t - hurtMs) / 200) };
    if (beat.kind === 'downed' && ms >= DOWNED_FALLS)
        heroPose = { clip: hero.spec.death, time: (ms - DOWNED_FALLS) / 1000, from: { clip: reel, time: (DOWNED_FALLS - HURT_IMPACT) / 1000 }, fade: Math.min(1, (ms - DOWNED_FALLS) / 100) };
    // He falls backwards, out towards the edge of the picture: slide him in a little as he goes down.
    const fallIn = beat.kind === 'downed' ? DOWNED_SLIDE * easeOut((ms - DOWNED_FALLS) / 400) : 0;
    // How far the blow throws him: a charged one much further (and off his feet), even behind a Tank's shield.
    const knock = beat.blocked ? 0.15 : charged ? (beat.tank ? 0.6 : 1.0) : beat.tank ? 0.22 : 0.4;
    hero.apply({
        x: homes.hero - knock * kick(t, 60, charged ? 800 : 500) + fallIn,
        lift: charged && t >= 0 && t < 300 ? 0.35 * Math.sin(Math.PI * t / 300) : 0,
        flash: beat.blocked ? 0.5 * pulse(t, 160) : charged ? pulse(t, 380) : beat.tank ? 0.7 * pulse(t, 220) : pulse(t, 260),
        flashColor: beat.blocked ? 0xbfe4ff : 0xff2020,
        ...patronGlow(beat, ms),
        ...heroPose,
    });

    const chest = hero.chest();
    if (beat.blocked) {
        fx.showSparks(chest, t / 1000, beat.seed, true);  // it glances off the shield
    } else if (onShield) {
        fx.showSparks(chest, t / 1000, beat.seed, false); // a Tank: it lands on the shield, and still hurts
        fx.showHurt(chest, t / 1000, beat.seed);
    } else {
        fx.showClaws(chest, t / 1000);
        fx.showHurt(chest, t / 1000, beat.seed);
    }
    fx.showShockwave(hero.root.position, t / 1000, charged, charged ? 1.6 : 1);
    if (charged) {
        fx.showSparks(chest, t / 1000, beat.seed + 1, true);
        const landed = hero.chest();  // the dust goes up on the floor between them, where the boss came down
        landed.set(mix(hero.root.position.x, foe.root.position.x, 0.5), 0.2, hero.root.position.z);
        fx.showSlamDust(landed, t / 1000, beat.seed + 2);
    }

    shake(stage, ms, charged
        ? jolt(ms - HURT_IMPACT, 0.34) + jolt(ms - CHARGED_SECOND_SHAKE, 0.12)
        : jolt(ms - HURT_IMPACT, 0.13));
    const zoom = 1 - (charged ? 0.15 : 0.06) * punch(ms - HURT_IMPACT, charged ? 700 : 500);
    return { zoom, focus: -0.5 * punch(ms - HURT_IMPACT, 900) };
}

/**
 * Which swing: a crit, a Pugilist's combo of 3 or more and a party combo have their own; a plain hit (and a
 * combo of 2, only made bigger) picks one by the beat's seed.
 */
function pickSwing(spec, beat) {
    if (beat.partyCombo || beat.comboCount >= 3) return spec.comboAttack;
    if (beat.crit) return spec.critAttack;
    return spec.attacks[beat.seed % spec.attacks.length];
}

/**
 * A staggered boss's stumble (0..1 of STUMBLE_BACK), t ms after the blow: knocked back fast, swaying where it
 * ends up, then back to its spot by about 1150 ms (the hit beat is 1.5 s).
 */
function stumble(t) {
    if (t < 0) return 0;
    if (t < 160) return easeOut(t / 160);
    if (t < 700) return 1 - 0.12 * Math.sin(((t - 160) / 540) * Math.PI * 2);
    return Math.max(0, 1 - easeInOut((t - 700) / 450));
}

/** A little over a monster's head, where dazed stars circle. */
function headOf(actor) {
    const at = actor.chest();
    at.y = (actor.spec.hover || 0) + (actor.spec.height || 2) * actor.holder.scale.y * 0.9;  // round its brow: higher goes out of the tall frame
    return at;
}

/** The beat's clock with the hit-stop in it: time stands still for length ms at the impact. */
function stopped(ms, impact, length) {
    if (ms < impact) return ms;
    return ms < impact + length ? impact : ms - length;
}

/** The camera shake: a fast wobble whose size is amount (world units). */
function shake(stage, ms, amount) {
    stage.shake.set(amount * Math.sin(ms * 0.13), amount * 0.7 * Math.cos(ms * 0.17));
}

/** A shake that's strongest the moment t passes 0 and dies away in about a quarter of a second. */
function jolt(t, size) {
    return t < 0 ? 0 : size * Math.exp(-t / 90);
}

/** 1 the moment t passes 0, fading to 0 over length ms. */
export function pulse(t, length) {
    return t < 0 || t >= length ? 0 : 1 - t / length;
}

/** Up quickly (80 ms), then back down by length ms: for the camera's punch in. */
function punch(t, length) {
    if (t < 0 || t >= length) return 0;
    return t < 80 ? t / 80 : 1 - (t - 80) / (length - 80);
}

/** A knockback: out in rise ms, then eased back home by back ms. */
export function kick(t, rise, back) {
    if (t < 0) return 0;
    if (t < rise) return easeOut(t / rise);
    return Math.max(0, 1 - easeInOut((t - rise) / back));
}

export function mix(a, b, p) {
    return a + (b - a) * p;
}

export function easeOut(p) {
    return 1 - Math.pow(1 - Math.min(1, Math.max(0, p)), 3);
}

export function easeInOut(p) {
    p = Math.min(1, Math.max(0, p));
    return p < 0.5 ? 2 * p * p : 1 - Math.pow(-2 * p + 2, 2) / 2;
}

/**
 * The hero's face during a beat, ms into it (a hero photo's expressions: js/battle3d/expressions.js), or null for its
 * usual face (blinking now and then). In step with the moments above:
 *   hit / kill   a grin as the blow lands (HIT_IMPACT), held through a kill's fall and burst
 *   watched      a teammate's kill: the grin from when the knight cheers (CHEER_FROM)
 *   hurt         a wince as the monster's blow lands (HURT_IMPACT); shocked from the start at a boss's charged blow;
 *                a smug grin when the shield takes it all (blocked)
 *   downed       shocked as the blow lands, then knocked out (X X) once fallen (DOWNED_FALLS)
 *   boss         the floor's kill, then shock as the boss lands (BOSS_LANDS)
 */
export function heroFaceIn(beat, ms) {
    if (beat.kind === 'enter' || beat.byPoison) return null;
    if (beat.hurt) {
        if (ms < HURT_IMPACT) return beat.charged ? 'shock' : null;
        if (beat.kind === 'downed') return ms < DOWNED_FALLS + 150 ? 'shock' : 'ko';
        if (beat.blocked) return ms < HURT_IMPACT + 700 ? 'grin' : null;
        return ms < HURT_IMPACT + (beat.charged ? 900 : 650) ? 'wince' : null;
    }
    if (beat.watching) return ms >= CHEER_FROM ? 'grin' : null;
    if (beat.kind === 'boss' && ms >= BOSS_LANDS) return ms < BOSS_LANDS + 1100 ? 'shock' : null;
    if (ms < HIT_IMPACT) return null;
    const kill = beat.kind === 'kill' || beat.kind === 'floor' || beat.kind === 'boss';
    return ms < (kill ? KILL_BURSTS + 900 : HIT_IMPACT + (beat.crit || beat.combo || beat.partyCombo ? 900 : 550)) ? 'grin' : null;
}
