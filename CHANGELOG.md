# Changelog

The numbers are those of our own builds, not of this repository.

## 97d9ad9, 25 December 2026

[proven]: written in the beta's own files or in a 2009 patch note. [deduced]: from later 2009 scripts, a 2009 video, or a cross-check. [ours]: our own choice, because no source says it. Lines without a tag fix faults of our server.

**Red [SOFT_ASSERT] lines in the chat**
- A champion in the air, for example hit by Rammus' Powerball, could be given a new path before landing. The game then drew it far too high, and a shot following it, such as Sivir's Ricochet, made the game write red error lines to everybody. Nobody gets a new path in the air any more. The same error was reproduced in the real client this way (2 flights), and did not come back with the fix (6 flights).
- If a game still reports an error of its own, it goes to the server log and no longer to the chat.
- A spell asked for too far away while in the air now waits for the landing. [ours]

**Karthus**
- A team that sees one end of the Wall of Pain sees all of it. [deduced]

**Known issues**
- What gave the champion a new path in the game of 25 December is not known: the log of that game does not say. Two ways to it were found and closed (a spell on a far target, and fear).
- Not yet seen on Windows. The Wall of Pain change has only been seen in simulated games.
- Now and then a minion still waits a few seconds, and a champion still stops for a moment just out of reach of its target.
- The sounds of the six [BETA] champions have not been listened to yet.
- With the character quality at its lowest in the game options, some spell icons show as a small picture in a black circle. This is the 2009 client itself; at the quality the launcher sets, they are normal.

## 74a7e51, 24 December 2026

[proven]: written in the beta's own files or in a 2009 patch note. [deduced]: from later 2009 scripts, a 2009 video, or a cross-check. [ours]: our own choice, because no source says it. Lines without a tag fix faults of our server.

**Minions**
- A minion that cannot get to its target now looks for another one, as in the beta's own minion script. [proven] It first takes an enemy already within reach. [ours] In 24 simulated games, waits of more than 4 seconds out of reach fell from 21 to 3.
- Minions that meet head-on in a lane go around each other instead of blocking. [ours]

**Champions**
- A champion who cannot attack for a moment still walks to the target you click. Rammus, sent at an enemy while rolling, used to stand still. [proven]
- A champion held between a wall and a minion gets free. [ours]
- After being thrown by Baron and recalling, a champion no longer disappears from the screen.
- Priscilla [BETA]: a new spiderling no longer makes the previous one look dead.
- Gavd [BETA]: many plants healing at once no longer freeze movement on the screen. The healing does not change.

**Medium bots** (Easy bots do not change) [ours]
- They sometimes wait a few seconds in the grass when an enemy champion walks towards them, and strike once it is in reach. This happens about once a game.
- They no longer change direction with every step of a unit they follow from afar.

**Known issues**
- Not yet seen on Windows. The bots' ambush has only been seen in simulated games, not in the real client.
- Now and then a minion still waits a few seconds, and a champion still stops for a moment just out of reach of its target.
- The sounds of the six [BETA] champions have not been listened to yet.
- With the character quality at its lowest in the game options, some spell icons show as a small picture in a black circle. This is the 2009 client itself; at the quality the launcher sets, they are normal.

## e1ade00, 24 December 2026

[proven]: written in the beta's own files or in a 2009 patch note. [deduced]: from later 2009 scripts, a 2009 video, or a cross-check. [ours]: our own choice, because no source says it. Lines without a tag fix faults of our server or launcher.

**Before the game**
- Champion selection now lasts its full 90 seconds, so there is time for runes and masteries. The game used to start 5 seconds after the last player confirmed their spells.
- A game could close a few seconds after it started, when the menu asked for it twice. It is now started once.

**Attacks and movement**
- When the target dies during the swing, the attacker no longer waits a whole turn before its next attack. [deduced from a game filmed in October 2009]
- An attack-move also attacks an enemy who cannot see you. [proven]
- A champion caught between minions and a wall gets out, two champions who meet beside a wall go around each other, and a minion no longer stays stuck between champions who stand still. [ours]

**Jungle**
- Dragon, golems, wolves, wraiths, lizards and elders deal 30% less damage to champions. Baron does not change. [deduced from an October 2009 video]
- A monster stops chasing a champion who becomes hidden. [deduced]
- A dead champion can still receive an elder's buff, for example when their poison finishes it. [deduced from the patch note that removed this in October 2009]

**Champions**
- Champions brought back by Zilean's ultimate or Guardian Angel keep their passive (Kayle, Alistar, Taric, Gangplank). [deduced]
- Karthus's Defile turns off when Zilean brings him back. [proven]
- The six [BETA] champions: every spell and attack now has a sound. All are borrowed from other champions, and only three of Rob's are named in his own files. [ours] Several of their original effects and gestures that were missing are now shown; when each one appears is partly deduced or guessed. Well's Water Elemental grows with level as its file says [proven]; its duration, cooldown and cost are still ours.

**Items** [deduced from September 2009 scripts]
- Items that give gold count from their own purchase, each on its own, and also while you are dead.
- Innervating Locket's aura works every 3 seconds without gaps.
- Archangel's Staff is no longer rounded.
- Guardian Angel shows the damage of the blow it stops.

**Medium bots** [ours; Easy bots do not change]
- They take jungle camps on their way, and go for the Dragon and Baron as a group.
- They time their attacks to kill minions, and keep long-cooldown ultimates for wounded enemies or group fights.
- They go back to shop once they have 2500 gold. Twisted Fate leaves the fountain with Gate.

**Known issues**
- Not yet seen on Windows. The new sounds were found by the game, but nobody has listened to them yet.
- Now and then a minion still waits a few seconds just out of reach of its target.
- After you open masteries during champion selection, the profile page keeps showing the old points. This is a fault of the 2009 menu itself; reopening the menu fixes it.

## 543007f, 23 December 2026

- Match history is no longer lost after a server restart for players who played one of the [BETA] champions.

**Known issues**
- Histories lost before this build come back only once they are put back from a backup.
- Not yet seen on Windows.

## 22e1b93, 23 December 2026

**Runes**
- Every account has all the greater runes again, without winning them.
- Runes you won and pages you made are kept.
- "Get Runes" gives nothing more, since you already have them.

**Known issues**
- Not yet seen on Windows.

## 377cc9d, 23 December 2026

**Moving and attacking**
- Champions walk around units that stand still. Before, they could bounce off a row of minions for many seconds. The rule is in the beta's own client.
- Clicking a target in range stops your champion at once, even while the next attack is not ready. Before, it kept walking the old way.
- An attack-move no longer starts again by itself after a death or Recall, and it ends when the place is taken.
- An attack-move ordered with an enemy already close turns to that enemy and forgets the place you clicked. After a walk or a stop, a champion only picks enemies within its attack range by itself. Both are deduced from the beta's files.

**Spells**
- A spell pressed during another one is no longer lost.
- A stun or a silence no longer cancels a spell that has already begun. A channeled spell still ends when stunned.
- Enemies now see the attack or spell that ends the stealth of Twitch and Evelynn.
- Percent penetration applies before flat penetration.
- The ultimates of Ashe, Twisted Fate, Gangplank and Karthus show their caster to enemies for a moment. How long is our guess.
- Anivia's egg starts with full health, and minions and turrets no longer defend it.
- A body under Zilean's Chrono Shift no longer dies from the next hit.

**Bots**
- Medium bots no longer change their mind several times a second near turrets.

**The six [BETA] champions**
- Health, armor and magic resistance per level are on the same scale as everyone else's.
- They have recommended items, chosen by us.
- The visuals of Astral Beam, Lockdown and Torrent end with the spell.
- Soul Drain lasts 3 seconds and Vortex 4, like their visuals.
- Rob's passive gives mana regeneration (our guess). Well's elemental has 440 health.

**Known issues**
- Close the launcher and start it again: the archive of the six champions has changed.
- Not yet seen on Windows.

## bea6a4b, 23 December 2026

**The six [BETA] champions: spells written again from their tooltips**
- Priscilla: Ensnare has the range of its level (80 to 260) and hurts on the way.
- Well: Vortex is aimed at a place, and the Water Elemental grows with its level.
- Averdrian: Astral Beam goes through shields and invulnerability, as its text says. Lockdown ends when its target is freed.
- Tabu: Soul Drain strikes twice a second and breaks when the target gets too far away.
- Rob: Ambush no longer ends when he uses an item or a summoner spell.
- Priscilla's Corpsemaker also ends when its target is freed.
- Their magic spells grow with ability power. How much is our guess, and the tooltip says so.

**Other champions**
- Morgana's Black Shield stops only what harms. Before, Ashe's W did 1575 damage to it instead of 175, Tryndamere's E hit several times, and Master Yi's Q did not strike.
- Anivia's Q works again after she was stunned during its gesture. This rule is ours.
- A level learned while Sion's E or Warwick's E is on counts at once.

**Known issues**
- The files of the six champions hold no script. What their texts leave out is taken from a similar spell of 2009, or guessed.
- Close the launcher and start it again: the archive of the six champions has changed.
- Not yet seen on Windows.

## 94b02ce, 23 December 2026

- **The announcer speaks again.** The settings of the beta asked for British sounds, which it does not have. The launcher corrects this in your copy at its next start. The texts are now the American ones too; a few of them differ, such as that of Gangplank's R.
- **Ranged attacks hurt when the shot arrives**, no longer before. Ashe's frost arrow hurt about a quarter of a second too soon.
- **Champions close in on somebody who runs away before they strike**, so fewer blows are lost. The distance comes from the beta's files; that it is used this way is deduced from its name.
- **Skill shots.** Somebody who walks towards a shot in a straight line is no longer passed without being touched, and the first one in its way is hit first.
- **Life steal no longer heals on turrets, inhibitors and the nexus**, as in the beta's own client.
- The sound of a blow is played by attacks only, no longer by each second of a burn or a poison, nor by spells.
- Jax's R, and other effects whose champion is not on your screen, no longer sound at the blue fountain.

**Known issues**
- First blood, double kill, penta kill and the return of an inhibitor stay without a voice: the beta does not have these recordings.
- The announcer has not been listened to yet, only seen to find its sounds. The voices of Ashe and Master Yi have not been listened to either.
- Not yet seen on Windows.

## 49e9224, 23 December 2026

- **The spells of the six [BETA] champions can be learnt.** The game showed no button for them, because files were missing in their archive. Close the launcher and start it again to get the new archive.
- Gavd's vines are small, as his text says. They were drawn wider than Gavd himself. The exact size is our choice.
- A turret whose target dies waits the time of one attack before it shoots the next one: about 1.9 seconds, no longer 1.
- The orb of Ryze's R also bounces on Ryze, without hurting him, as the beta's own script says.

**Known issues**
- The pause of the turrets is deduced from two games filmed in September and October 2009, after the beta.
- The voices of Ashe and Master Yi have not been listened to yet.

## d29b3b3, 23 December 2026

- **Six unreleased champions, online too.** Tabu, Averdrian, Gavd, Rob, Priscilla and Well can be picked, marked [BETA] after their name. They never came out; they are rebuilt from the files of March 2009, and what those files do not say is our choice. The launcher fetches their files (21 MB) at its next start. Everybody in a game needs them: if somebody does not have them yet, the menu says so.
- Alistar's W strikes as he arrives. A target that walks is no longer missed.
- Morgana's R strikes a second time only when the shackles held for the full 4 seconds.
- Anivia's egg is no longer broken by a second blow of the same moment.
- Master Yi goes on to attack the champion he struck first with his Q.
- The marks of Karthus's R go away when the spell is broken off.
- Twisted Fate's Gate takes 4 seconds, as in the beta's own file. Its tooltip says 3.
- A champion that Baron Nashor throws out of sight goes back to its target, also when it lands still stunned.
- Champions sent to the same place come to rest beside each other. They kept pushing until the next order. This rule is ours.
- The second lizard of the blue side's ancient golem stands where a video of October 2009 shows it.

**Known issues**
- The course of the five spells above (Alistar to Karthus) is that of a later version of the game, with the numbers of the beta.
- The place of the lizard is deduced from a film made after the beta.
- The voices of Ashe and Master Yi, changed in the last build, have not been listened to yet.
- Not yet seen on Windows.

## 6433585, 23 December 2026

- **Twisted Fate's W works again.** Blue, red and gold stay half a second each, and the first card is drawn by lot. The card you keep is the one you see when you press the key, even with a slow connection. Your next attack throws that card, blue included. An attack that has only just begun starts again with the card. This is how a later version of the game does it, by choice; the damage stays that of the beta. A film of November 2009 still shows the old, uneven rhythm.
- **Voices.** Twisted Fate and Ashe when they walk, and Master Yi when he attacks, now say all their lines. The beta always played the first one. The launcher changes this in your copy of the game at its next start.
- Soraka's W heals 13 times, no longer 14.
- Turrets that choose between two minions avoid the one that their own side already fights.
- Inner and inhibitor turrets get their first damage increase one minute sooner (7:00 and 16:00).

**Known issues**
- The new voices of Ashe and Master Yi have not been listened to yet.
- The turret changes are deduced from films of September and October 2009, after the beta.
- Not yet seen on Windows.

## d2ecf70, 23 December 2026

- **Smoother spell effects.** The 2009 game moves its characters with every picture, but the effects of spells 30 times a second at most, so they jumped behind what they follow. They now move with every picture. This is a deliberate difference from 2009 and changes only what is drawn. To get the old motion back, write `SmoothEffects=0` under `[General]` in `Game\DATA\CFG\game.cfg`.
- Veigar's cage: no more flash at its end, and it no longer plays again when the camera comes back to the place.
- The same fault is corrected for effects of Twisted Fate, Fiddlesticks, Tryndamere, Jax, Karthus (W) and Taric.
- Gangplank's Q, Veigar's Q and Rammus's W show their effect once instead of twice.
- The Karthus bot turns his E on only when somebody is close enough to be hurt. Same rule for Amumu's aura.
- The server finds paths faster, with fewer peaks of work.

**Known issues**
- The smooth effects were seen under wine only, never on Windows with a real graphics card. They were measured with four champions (Annie, Ashe, Ryze, Kayle).
- That a cage lost from sight no longer comes back was checked by the rules and by reproducing the fault, not with an enemy Veigar in a real game.

## 0cf5552, 23 December 2026

- In big fights near a nexus, minions hardly stay pinned and trembling any more. Stops of 2 seconds or more in one full game: 25 s in all, against 231 s in the game before. One game of each version, so the direction is clear but not the exact factor.
- Buildings close slightly less ground around them, as in the beta's client.
- New minions are made on free ground when others already stand at their barracks. This is our own rule.
- Gavd is no longer shut in by his own plants. This is our own rule. It has not been seen in the real client.
- `server.log` tells whether the abandoned champions were added to the game, or why not.

**Known issues**
- How the 2009 server moved minions is unknown; part of these rules are our choice.
- Nobody has played this build on Windows yet.

## 567608c, 23 December 2026

- Spells: an order given during a spell or a stun is kept and carried out afterwards, instead of being lost.
- Spell effects: a renewed effect no longer starts again from the beginning. Effects are drawn in high quality, 30 steps a second instead of 20. The launcher raises `EffectsQuality` to 3 once, at its first start; a later choice of the player stays.
- Size of spells, for all champions, read in the code of the beta's client: round areas reach less far, line missiles (Sivir, Amumu) are wider.
- Basic attacks: when an attack is broken off, its gesture and its missile stop on the screen too. The second gesture, cut after a third of a second, is no longer played.
- Minions walk around those who already fight. Champions no longer bump into invisible objects on the screen (puddles of Poison Trail, Mega Adhesive).
- Jungle: the lizard of the blue golem camp is no longer behind a wall. Attack gestures of monsters are seen more often.
- Six abandoned champions (Tabu, Averdrian, Gavd, Rob Blackblade, Priscilla, Well): the code is in, but they are not offered until `champions-abandonnes.zip` stands beside the program on the server. Online they are refused as long as one player of the game does not have their files. Their files come from closed beta 1; part of their scripts is our own work.

**Known issues**
- How the 2009 server moved minions is unknown; walking around fighters is our choice.
- Nobody has watched this build on Windows yet.
- In big fights near a nexus, minions can stay pinned for 10 to 20 seconds and tremble on the screen. A fix is written and is being tried in a full game; it is not in this build.

## 75233d1, 23 December 2026

- The invisible wall at the foot of the fountain steps is gone, on both sides. The nexus, inhibitors, turrets, shops and minion paths were shifted on the server. They now stand where the game shows them.
- Minions and turrets answer calls for help by urgency: a champion attacked by a champion comes first.
- Units that the game showed in the wrong place are put back in their place more often.
- The mastery page accepts every choice that the 2009 menu allows.
- Online, in games with two or more players: whoever gives no order for 8 minutes is warned in the chat, then by a message box, then disconnected, as in the 2009 patch notes. After "OK" the game starts again and the player is back. The server owner can change the time or turn this off (`MinutesAway`, 0 = never).

**Known issues**
- Spells, basic attacks and jerky effects are still being worked on. This build does not fix them.
- The two times of the inactivity warnings (6 and 7 minutes) are a guess.
- No full ten-champion game was watched in the real client on this build.

## 641a2b3, 23 December 2026

**Buildings**
- Inhibitors and the nexus can be attacked once their turrets are down, by right click or attack-move.
- Destroyed inhibitors and nexuses explode. Turrets show their beam on the target, and units that go for your champion are outlined in orange.

**Game rules**
- Death time grows after 30 minutes, by up to 1.44 times.
- A killed champion is worth 60 % of the experience of its next level.
- Turret shots can be dodged. "Dodge!" and "Invulnerable!" are shown.
- A silence no longer stops a channel. A spell fails if its target gets out of range during the cast.
- Each teammate who left gives the others 5 gold and 10 % experience more.
- Whoever attacks a champion is briefly visible, with the units around.
- The cannon minion, then the super minion, leave last in a wave.
- Walls and grass block the sight of wards.
- The camera follows Recall.
- "has left!" is shown for a player who quits.

**Spells**
- Corrections to Twisted Fate, Taric, Jax, Gangplank, Tryndamere, Anivia, Nunu, Warwick, Tristana, Twitch, Kassadin and others.
- Bouncing spells are drawn as one missile that jumps from target to target.
- The channels of Warwick, Fiddlesticks and Karthus (R) are not stopped by another order.
- Teemo's mushrooms have 110 health.

**Items, masteries, summoner spells**
- Tiamat, Vision Ward, Thornmail, Rylai's Scepter, Abyssal Scepter, auras and the Utility mastery corrected.
- Renewal Shell and Pendant of Zephiris are no longer sold.
- Promote waits 5 minutes at the start of a game. Clairvoyance is stopped by walls.

**Jungle**
- Experience is shared within 1250. Monsters regain health.
- 25 more gold for whoever kills the dragon or Baron Nashor.

**Menu**
- Runes are won as in the beta: everybody starts with none, draws them in "Get Runes" (up to 90) and trades them in "Combiner". Older pages lose the runes that the player has not won.
- Normal games with a queue (5 against 5, so ten players), results and match history, champion pages, summoner search, three rune pages in a new rune book.

**Connection**
- Games hold better through packet loss and short cuts (under 30 seconds). A player whose line changes port stays in.

**Known issues**
- Not yet tried on Windows.
- The nexus announcement names the wrong team, without the player's name. This is an error of the 2009 client itself.
- Influence points and experience at the end of a game stay at 0: the 2009 formula is unknown.
- Custom games on the winter map only if the server has its map file.
- Some rules, such as how minions choose a target, are deduced or guessed: the 2009 server was never published.
