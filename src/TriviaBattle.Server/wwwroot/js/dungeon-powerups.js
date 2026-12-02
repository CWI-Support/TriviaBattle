// Power-ups on the station screen (Dungeon format). The rules are on the server (DungeonRun); this only
// draws what the snapshot's delve says:
//   - the slot: a row across the bottom of the player plate with the power-up you hold, lit like the
//     action button that uses it (nothing at all with empty pockets),
//     and what's armed (a Fireball ready, a Shield or Mirror Shield up, Lucky Dice ready). A Freeze shows on the
//     hourglass instead (DungeonView.enemy), which thaws by itself: a mark here would need a redraw to go away.
//   - a pop over the monster strip when one is used ("POTION! Ann +50 HP"), once per use, and on the screen of a
//     rival one was thrown at (a Fog Bomb, Tiny Hourglass, Shuffle Hex or Cursed Question; noticeSabotage: "FOGGED!",
//     "HEXED!", "BLOCKED!" when their Shield soaked it, "REFLECTED!" when their Mirror Shield sent it back: the thrower's
//     own pop then says it came back at them). The hex's swap and the curse's mark are drawn on the question
//     (DungeonEncounter).
// Finding one is part of the battle beat (DungeonBattle.stamps: LOOT!). The 50/50's hidden answers are
// drawn by DungeonView.station (is-eliminated); the Time Crystal's seconds show as the clock's "+20s".
// Needs ui.js, theme.js, pixel-sprites.js and dungeon-view.js on the page. Styles: css/dungeon-powerups.css.

const DungeonPowerUps = {
    /** The power-up's name, in the theme's words. Literal keys, so ThemeFilesTests can check them. */
    name(kind) {
        switch (kind) {
            case 'Potion': return Theme.text('dungeon.powerUpPotion');
            case 'Fireball': return Theme.text('dungeon.powerUpFireball');
            case 'Freeze': return Theme.text('dungeon.powerUpFreeze');
            case 'FiftyFifty': return Theme.text('dungeon.powerUpFiftyFifty');
            case 'Shield': return Theme.text('dungeon.powerUpShield');
            case 'TimeCrystal': return Theme.text('dungeon.powerUpTimeCrystal');
            case 'PhoneAFriend': return Theme.text('dungeon.powerUpPhoneAFriend');
            case 'FogBomb': return Theme.text('dungeon.powerUpFogBomb');
            case 'TinyHourglass': return Theme.text('dungeon.powerUpTinyHourglass');
            case 'MirrorShield': return Theme.text('dungeon.powerUpMirrorShield');
            case 'LuckyDice': return Theme.text('dungeon.powerUpLuckyDice');
            case 'ShuffleHex': return Theme.text('dungeon.powerUpShuffleHex');
            case 'CursedQuestion': return Theme.text('dungeon.powerUpCursedQuestion');
            default: return UI.escape(kind);
        }
    },

    icon(kind, cssClass = 'dg-icon') {
        return PixelSprites.html(`icon-pu-${kind}`, cssClass);
    },

    /** The slot on the player plate: what you hold and what's armed. Nothing when there's neither. */
    slot(delve) {
        const held = delve.powerUp;
        const armed = [
            delve.fireballReady ? `<span class="dg-armed is-fireball">${DungeonPowerUps.icon('Fireball')}${Theme.text('dungeon.armedFireball')}</span>` : '',
            delve.shielded ? `<span class="dg-armed is-shield">${DungeonPowerUps.icon('Shield')}${Theme.text('dungeon.armedShield')}</span>` : '',
            delve.mirrored ? `<span class="dg-armed is-mirror">${DungeonPowerUps.icon('MirrorShield')}${Theme.text('dungeon.armedMirror')}</span>` : '',
            delve.diceReady ? `<span class="dg-armed is-dice">${DungeonPowerUps.icon('LuckyDice')}${Theme.text('dungeon.armedDice')}</span>` : '',
        ].join('');
        if (!held && !armed) return '';
        const inHand = held
            ? `<div class="dg-slot-held">
                   ${DungeonPowerUps.icon(held, 'dg-slot-icon')}
                   <b class="dg-slot-name">${DungeonPowerUps.name(held)}</b>
                   <small class="dg-slot-press">${Theme.text('dungeon.powerUpPress')}</small>
               </div>`
            : '';
        return `
            <div class="dg-slot ${held ? 'is-full' : ''}">
                ${inHand}
                ${armed ? `<div class="dg-slot-armed">${armed}</div>` : ''}
            </div>`;
    },

    /**
     * If a power-up was used since this key was last drawn, starts its pop (an effect under the key, so
     * a redraw carries it on). Teammates' uses show too when they're aimed at you (a Potion).
     */
    noticeUse(key, delve, nameOf, delay = 0) {
        const use = delve.lastPowerUp;
        const before = DungeonView.seen[key];
        DungeonView.seen[key] = use?.number || 0;
        if (before === undefined || !use || use.number === before) return;
        DungeonView.effect(key, DungeonPowerUps.pop(use, nameOf), 1800, delay);
    },

    /**
     * A rival's power-up that came at you (delve.lastSabotage), once: "FOGGED! Ann threw a Fog Bomb", "HEXED!", "CURSED!",
     * "BLOCKED!" when your Shield soaked it, or "REFLECTED!" when your Mirror Shield sent it back at them. The fog, the
     * hex's swap and the curse's mark are drawn on the question (DungeonEncounter). Your own, bounced back at you (sabotage.bounced), is your
     * use's pop instead ("Bob's Mirror Shield sent it back at you!"), which comes up at the same moment.
     */
    noticeSabotage(key, delve, delay = 0) {
        const sabotage = delve.lastSabotage;
        const before = DungeonView.seen[`${key}:sabotage`];
        DungeonView.seen[`${key}:sabotage`] = sabotage?.number || 0;
        if (before === undefined || !sabotage || sabotage.number === before || sabotage.bounced) return;
        const values = { name: sabotage.fromName, powerUp: Theme.raw(DungeonPowerUps.name(sabotage.powerUp)) };
        const title = sabotage.reflected ? Theme.text('dungeon.sabotageReflected', values)
            : sabotage.blocked ? Theme.text('dungeon.sabotageBlocked', values)
            : DungeonPowerUps.sabotageTitle(sabotage.powerUp, values);
        const icon = sabotage.reflected ? 'MirrorShield' : sabotage.blocked ? 'Shield' : sabotage.powerUp;
        const detail = sabotage.reflected ? Theme.text('dungeon.sabotageReflectedFrom', values) : Theme.text('dungeon.sabotageFrom', values);
        DungeonView.effect(key, `
            <div class="dg-pu-pop is-sabotage ${sabotage.blocked || sabotage.reflected ? 'is-blocked' : ''} is-${sabotage.powerUp}">
                ${DungeonPowerUps.icon(icon, 'dg-pu-pop-icon')}
                <div class="dg-pu-pop-name">${title}</div>
                <div class="dg-pu-pop-detail">${detail}</div>
            </div>`, 1800, delay);
    },

    /** The big word on your screen when a rival's power-up lands on you. Literal keys, so ThemeFilesTests can check them. */
    sabotageTitle(kind, values) {
        switch (kind) {
            case 'FogBomb': return Theme.text('dungeon.sabotageFog', values);
            case 'ShuffleHex': return Theme.text('dungeon.sabotageHex', values);
            case 'CursedQuestion': return Theme.text('dungeon.sabotageCurse', values);
            default: return Theme.text('dungeon.sabotageTiny', values);
        }
    },

    /** "POTION!" with what it did underneath. */
    pop(use, nameOf) {
        const values = { name: nameOf(use.targetOwnerId), amount: use.amount };
        let detail;
        switch (use.powerUp) {
            case 'Potion': detail = use.revived ? Theme.text('dungeon.usedRevive', values) : Theme.text('dungeon.usedPotion', values); break;
            case 'Fireball': detail = Theme.text('dungeon.usedFireball', values); break;
            case 'Freeze': detail = Theme.text('dungeon.usedFreeze', values); break;
            case 'FiftyFifty': detail = Theme.text('dungeon.usedFiftyFifty', values); break;
            case 'Shield': detail = Theme.text('dungeon.usedShield', values); break;
            case 'TimeCrystal': detail = Theme.text('dungeon.usedTimeCrystal', values); break;
            case 'PhoneAFriend': detail = Theme.text('dungeon.usedPhoneAFriend', values); break;
            case 'FogBomb':
            case 'TinyHourglass':
            case 'ShuffleHex':
            case 'CursedQuestion':
                detail = use.reflected ? Theme.text('dungeon.usedReflected', values)
                    : use.blocked ? Theme.text('dungeon.usedBlocked', values)
                    : use.powerUp === 'FogBomb' ? Theme.text('dungeon.usedFogBomb', values)
                    : use.powerUp === 'ShuffleHex' ? Theme.text('dungeon.usedShuffleHex', values)
                    : use.powerUp === 'CursedQuestion' ? Theme.text('dungeon.usedCursedQuestion', values)
                    : Theme.text('dungeon.usedTinyHourglass', values);
                break;
            case 'MirrorShield': detail = Theme.text('dungeon.usedMirrorShield', values); break;
            case 'LuckyDice': detail = Theme.text('dungeon.usedLuckyDice', values); break;
            default: detail = '';
        }
        return `
            <div class="dg-pu-pop is-${use.powerUp}">
                ${DungeonPowerUps.icon(use.powerUp, 'dg-pu-pop-icon')}
                <div class="dg-pu-pop-name">${DungeonPowerUps.name(use.powerUp)}!</div>
                <div class="dg-pu-pop-detail">${detail}</div>
            </div>`;
    },
};

// The power-ups' pixel icons (placeholders, like every sprite in pixel-sprites.js).
Object.assign(PixelSprites.SPRITES, {
    'icon-pu-Potion': {
        palette: { k: '#000000', g: '#c9d6e3', r: '#ff3b6b', w: '#ffd0dc', c: '#8a5a2b' },
        rows: ['...ccc...', '...kgk...', '...kgk...', '..kgggk..', '.krrrrrk.', 'krwrrrrrk', 'krrrrrrrk', 'krrrrrrrk', '.krrrrrk.', '..kkkkk..'],
    },
    'icon-pu-Fireball': {
        palette: { k: '#000000', r: '#ff3b1f', o: '#ff9a1f', y: '#ffe04a' },
        rows: ['....r....', '...ror.r.', '..roor.r.', '.rooyor..', '.royyyor.', 'royyyyyor', 'royyyyyor', '.royyyor.', '..rooor..', '...rrr...'],
    },
    'icon-pu-Freeze': {
        palette: { b: '#7fd4ff', w: '#ffffff' },
        rows: ['....b....', '.b..b..b.', '..b.w.b..', '...bwb...', 'bbwwwwwbb', '...bwb...', '..b.w.b..', '.b..b..b.', '....b....'],
    },
    'icon-pu-FiftyFifty': {
        palette: { k: '#000000', y: '#ffd23f', w: '#ffffff' },
        rows: ['kkkkkkkkk', 'kyyyykwwk', 'kykkykwkk', 'kyyyykwwk', 'kkkyykkwk', 'kyyyykwwk', 'kkkkkkkkk'],
    },
    'icon-pu-Shield': {
        palette: { k: '#000000', s: '#9aa7b8', S: '#5f6b7c', y: '#ffd23f' },
        rows: ['kkkkkkkkk', 'ksssysssk', 'ksssysssk', 'kyyyyyyyk', 'ksssysssk', '.kSSySSk.', '..kSySk..', '...kyk...', '....k....'],
    },
    'icon-pu-PhoneAFriend': {
        palette: { k: '#000000', r: '#ff5a5a', R: '#b52a2a', w: '#ffffff' },
        rows: ['.kkk..kkk.', 'krrrkkrrrk', 'krRRRRRRrk', 'kk.kkkk.kk', '...krrk...', '..krwwrk..', '.krwrrwrk.', '.krrrrrrk.', '.kkkkkkkk.'],
    },
    'icon-pu-FogBomb': {
        palette: { k: '#000000', g: '#5a5266', G: '#3a3444', f: '#c9c2d6', y: '#ffd23f' },
        rows: ['.....y.f.', '....ky.ff', '...kk..f.', '..kggk...', '.kggggk..', 'kgggGGgk.', 'kggGGGgk.', 'kgGGGGgk.', '.kGGGGk..', '..kkkk...'],
    },
    'icon-pu-TinyHourglass': {
        palette: { k: '#000000', w: '#c9b38a', s: '#ffd23f', r: '#ff3b3b' },
        rows: ['..kkkkk..', '..kssskr.', '...ksk.r.', '....k..r.', '...kwk.r.', '..kwwwk..', '..kkkkk..'],
    },
    'icon-pu-ShuffleHex': { // crossed arrows, in hex purple
        palette: { k: '#000000', p: '#c58bff', P: '#7a3fd0' },
        rows: ['......kk.', 'kkk..kppk', 'pppk.kPpk', '..kpkk.k.', '...kPk...', '..kpkk.k.', 'pppk.kPpk', 'kkk..kppk', '......kk.'],
    },
    'icon-pu-CursedQuestion': { // a smouldering purple question mark
        palette: { k: '#000000', p: '#b56bff', w: '#f3e3ff' },
        rows: ['..kkkkk..', '.kpwpppk.', 'kppkkkppk', '.kk..kppk', '....kppk.', '...kppk..', '...kppk..', '....kk...', '...kppk..', '...kkkk..'],
    },
    'icon-pu-MirrorShield': {
        palette: { k: '#000000', y: '#ffd23f', s: '#b8e6ff', S: '#5fa8d8', w: '#ffffff' },
        rows: ['kkkkkkkkk', 'kyyyyyyyk', 'kywsssSyk', 'kyswssSyk', 'kysswsSyk', '.kysswyk.', '..kysyk..', '...kyk...', '....k....'],
    },
    'icon-pu-LuckyDice': {
        palette: { k: '#000000', w: '#fff6e0', g: '#d8cbb0', r: '#e02a3a' },
        rows: ['kkkkkkkkk', 'kwwwwwwgk', 'kwrwwwrgk', 'kwwwwwwgk', 'kwwwrwwgk', 'kwwwwwwgk', 'kwrwwwrgk', 'kgggggggk', 'kkkkkkkkk'],
    },
    'icon-pu-TimeCrystal': {
        palette: { k: '#000000', c: '#b56bff', C: '#7a3fd0', w: '#f3e3ff' },
        rows: ['...kkk...', '..kwcck..', '.kwccCCk.', 'kwcccCCCk', 'kcccCCCCk', '.kccCCCk.', '..kcCCk..', '...kCk...', '....k....'],
    },
});
