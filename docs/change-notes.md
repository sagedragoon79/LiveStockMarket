# Change notes (Steam Workshop format)

Newest first. Paste the BBCode block of a version into the Workshop change note when publishing it.

## 1.3.0 — December 29, 2026

```
[h2]1.3.0 — 1.2 playtest fix, Prepare for Removal[/h2]
[list]
[*]Fixed for the Farthest Frontier 1.2 playtest: sheep gave blueprints instead of wool, because the game's new Blueprints item took the item number the mod used for wool. The mod now runs on both 1.1 and 1.2. Wool and the garments also have rows in 1.2's reworked Trading Center window. Blueprints your sheep already produced may stay blueprints.
[*]Prepare For Removal: a new switch, in a Removal group in the settings, that converts the open save so it loads in the game without the mod. Sheep and Pig barns become goat barns, wool becomes hides one for one, and Winter Boots, Winter Cloaks and Woolen Clothes become shoes, hide coats and linen clothes with their wear kept. The mod's recipes finish their work orders and turn off, and the quotas, storage filters and Trading Center requests for the mod's items are cleared. Every herd is held at its vanilla size and the extra animals go to the butcher, so build more barns first if you want to keep them. Then save to a new slot, so you keep the original, and unsubscribe. Only the open save is affected.
[*]A relocated Sheep or Pig barn keeps its mode and its fleece growth, even if you save while it is being rebuilt.
[*]Fixed: upgrading a Sheep barn to tier 2 reset its fleece growth.
[*]The badge over a Sheep or Pig barn on the map shows a sheep or pig head instead of a goat, and so does the barn list when you divide a herd.
[*]Sheep at the butcher: one and a quarter times the meat and one and a half times the tallow of a goat, the same hide, and the wool on their back. The three multipliers are settings, in a Sheep group that now also holds the shearing settings.
[*]Butchering bonuses carry fractions over to the next animal, so a multiplier such as 1.25 adds up exactly over a herd. This applies to pigs too.
[/list]
```

## 1.2.1 — October 21, 2026

```
[h2]1.2.1 — Armor fix[/h2]
[list]
[*]Fixed: archers, light infantry and other soldiers who wear the hide coat as armor, and tower guards, showed a missing armor icon and never fetched a hide coat while wearing a Winter Cloak. The cloak no longer stands in for the hide coat on soldiers and guards, so they fetch a real hide coat for armor as in the base game, and guards are no longer offered cloaks. Everyone else still wears the cloak as a warmer hide coat.
[/list]
```

## 1.2.0 — September 29, 2026

```
[h2]1.2.0 — Bigger Herds[/h2]
[list]
[*]Capacity settings for every livestock building type: cow barn, goat barn, chicken coop, stable, dog kennel and cat kennel. Each raises the maximum herd size up to twice vanilla. The goat barn setting covers goats, sheep and pigs alike.
[*]The herd-size slider in the building's window reaches the new maximum, and new buildings start at it. A building set to the maximum follows the setting when you change it; a herd size you picked by hand stays.
[*]Lowering a setting below a herd sends the extra animals to the butcher, the same as lowering the herd size in the building's window.
[*]A new Capacity group in the settings. All six apply live.
[*]Fixed: villagers, soldiers included, went without shoes, linen clothes or a hide coat whenever any matching wool garment was in storage, even with plenty of the vanilla items. They now take whichever of the two they reach first.
[*]Fixed: worn Winter Boots, Winter Cloak and Woolen Clothes never appeared in a villager's window. They now show in the Villager Storage panel's Clothing section beside the vanilla clothing, soldiers included.
[*]Clothing errands are urgent: villagers and soldiers fetch missing shoes, linen clothes, a hide coat or a wool garment before ordinary hauling and stocking, with the same priority the game gives an archer's missing arrows. This should help large towns keep clothing happiness at full.
[/list]
```

## 1.1.0 — September 19, 2026

```
[h2]1.1.0 — Pigs[/h2]
[list]
[*]Pigs: a third mode on every goat barn, Goats / Sheep / Pigs. A Pig Barn's animals become pigs with their own body and animations, newborns and purchased goats arrive as pigs, and the herders stop milking.
[*]Truffle pigs: from spring through autumn each grown pig turns up mushrooms in proportion to the trees inside the barn's grazing area (full rate at 12 trees, 0.05 per pig per day). They collect in the barn and haulers carry them out. No herder time.
[*]Butchering a pig gives twice the meat, twice the tallow and one and a half times the hide of a goat. Pigs breed at twice the goat rate and produce one and a half times the waste. All five are settings.
[*]Pig sounds: grunts now and then, quiet breathing up close, a squeal at the butcher, and a grunt when you click a pig or a Pig Barn instead of the goat's bell and bleat, all through the game's sound sliders. A Sounds settings group: on or off, volumes, grunt interval, range, and which grunt answers a click.
[*]Tallow candles: a second Candle Shop recipe that uses tallow instead of wax, twice the wax count by default.
[*]Pig name and icons on the animals and in the barn window; Pig Barn / Large Pig Barn naming.
[*]Fixed: the Trading Center's Keep in Stock checkbox for wool, Winter Boots, Winter Cloak and Woolen Clothes unticked itself when the window was reopened, and the target stock dropped after each sale. It now stays ticked and holds the target.
[*]Settings: a Pigs group (meat, tallow, hide, breeding and waste multipliers, mushrooms per pig per day, trees for full yield, mushroom capacity), a Recipes group (tallow candles on or off, tallow per wax), and Pig Model / Pig Size under Visuals.
[/list]
```

## 1.0.0 — September 5, 2026

```
[h2]1.0.0 — Initial release[/h2]
[list]
[*]Goats / Sheep switch on every goat barn (both tiers), saved with the barn. A Sheep Barn's animals become sheep, newborns and purchased goats arrive as sheep, and the herders shear wool in season.
[*]Wool: a new item, stored with hides, counted in the Settlement Items window, carried by the agricultural and hunter-and-herder traders, traded at the Trading Center.
[*]Shearing: fleece grows over 240 days, shorn once a year during days 78 to 200, 4 wool per fully grown sheep. Growth banks across a switch to Goats and back.
[*]Wool garments: Winter Boots (Cobbler Shop), Winter Cloak (Tannery) and Woolen Clothes (Weaver) as extra recipes beside the vanilla ones. Each is a trade good and a 25% warmer replacement for shoes, hide coat and linen clothes; villagers prefer them while in stock.
[*]Sheep model, name and icon on the animals; sheep icons in the barn window; "Shearing Sheep" herder task; worn garments show their own icon in the villager window.
[*]Settings in Keep Clarity's F10 panel (or MelonPreferences.cfg): garments, shearing and visuals, nearly all live.
[/list]
```
