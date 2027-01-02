# Changelog

## 0.9.99
- Large rivers stay whole from one 16 km river tile to the next. Each tile plans its rivers by itself and sees only some of the land around it, so two neighbouring tiles could lead the same large river down different valleys. Near the line between them it then shrank to a stream at one point, while the other valley held a river a few blocks above its own floor that dropped into the main river further on. A tile now takes over the large rivers its neighbours planned: its own run to where theirs begin and go on from where theirs end.
  - Where that would take a river over ground more than 3 blocks higher than its best way out or than the ground it came through, or up a river that runs the other way, it is left as it was. A break can remain there.
  - A river that leaves a tile and comes back in no longer counts twice, which made some rivers wider than their land can feed.
  - Needs a new world; worlds whose river settings were locked before 0.9.99 keep their rivers, so new chunks still meet the old ones (`SharedCourses`, settings version 84).
- Holds the granite mountains of 0.9.98. There was no release numbered 0.9.97.

## 0.9.98
- Granite mountains in dry land are granite. Dry land wears into mesas, and the mod did that on any rock: it cut steps into granite and laid a coat of sandstone, shale and claystone 48 blocks deep over it, which followed the mountain's shape. Granite has no beds to wear into steps.
  - Steps now form only where enough bedded rock lies under the ground, and fade out towards granite and other old rock.
  - The layers of a mesa take the place of bedded rock only, and go down to sea level or to the old rock under them, so they keep their own heights instead of ending 48 blocks under the ground.
  - Real mesas keep their thin layers.
  - Needs a new world; worlds whose river settings were locked before 0.9.98 keep their mountains and rock, so new chunks still meet the old ones (`StepsOnBeds`, settings version 83).

## 0.9.96
- Thin wisps of mist lie over rivers, lakes, ponds and swamps on cool, calm mornings, from before sunrise until about ten. Some mornings have hardly any, and there is none in rain, wind, frost or warm air, or while the weather already brings haze.
- Whitecaps break on the open sea and on large lakes when the wind is strong, more of them the stronger it is.
- Large lakes have small, quick waves along their shores. Ponds stay still.
- Rivers foam below steps and where walls squeeze them, and the foam of waterfalls floats off downstream.
- All of it also in land that is already there, and it follows `WaterEffects` and the game's particle setting. Wide water has only a few blocks at work, and only while the weather is right.

## 0.9.95
- The waterfall, rapids and shore effects of 0.9.94 and the faster map of 0.9.93 in one build. Each was made on top of 0.9.92 without the other.

## 0.9.94
- Waterfalls spray and roar. The mod's falling water was of a kind for which the game makes no particles, and no sound where it lands on water. It now sprays from its sides and sounds like the game's own waterfalls, and where it lands it throws up droplets and mist, more the higher the fall.
- Steep reaches of rivers foam like the game's rapid water, where they only had the faint specks of calm water.
- Specks drift on the surface of a river only. They were also made all the way down to the bed, out of sight; by calculation a wide river alone could fill the game's limit for particles and leave no room for others, such as the spray of a fall. Calm water has fewer of them, and they stop where rivers take up 40% of the limit.
- Waves along the sea: lines of foam come in every few seconds and run up beaches, and break into spray and mist against cliffs. The stronger the wind and the more open the water, the more there is; pools and narrow inlets stay calm. This works on any sea water, with or without the mod's own terrain, and around salt lakes.
- All of it also in land that is already there. The new setting `WaterEffects` makes the mist, droplets and foam weaker or stronger, from 0 (none) to 3, and the game's particle setting applies too.

## 0.9.93
- The mod draws the minimap and the world map itself, so the Fast Map mod is no longer needed. It works the same on game 1.22.7 and 1.23.
  - New land shows on the map about 0.2 seconds after its chunks arrive, with the map open or closed and as far as you can see. Chunks are drawn again when the ones beside them arrive, so no faint lines stay along their edges, and when their blocks change.
  - The explored map opens from prepared pictures, each 1024 by 1024 blocks, with small ones for the zoomed-out map. They are made from the game's own map file the first time a place is looked at, which can take some seconds for a large explored world. In a test, 40,000 chunks showed after 2.7 seconds the first time and 0.25 seconds from then on.
  - The world map zooms out to 0.1 instead of 0.25 (`WorldMapMinZoom`), and map icons keep their smallest size there.
  - The explored map is kept in the game's own map file as before, so nothing is lost by adding or removing the mod. `.map redraw` and `.map purgedb` work as they did, and `.map status` tells what the map is doing.
  - While Fast Map is installed it keeps drawing the map, and the mod says so in the chat once a world is open. Take it out of the Mods folder to switch. Its preview of unexplored land and its climate maps are not included.
  - It can be turned off with `FastWorldMap`. Each player needs the mod for it, as for the rest of the mod. Existing worlds too; no land changes.

## 0.9.92
- The faster sunlight of 0.9.90 and the lower memory use of 0.9.91 in one build. Each was made on top of 0.9.89 without the other.

## 0.9.91
- Less memory used while chunks are made: 1.3 MB for each new chunk column instead of 3.2 MB on a test server with game 1.23.0-rc.1 and 6 world generation threads (1.8 instead of 3.1 MB with 1.22.7), so the clean-up that stops every thread for a moment comes about half as often. Chunks are made about as fast as before.
  - The game's queue of waiting chunks made a few small objects each time it asked whether the chunks next to one were ready, many thousands of times a second. It now gets its answer without them.
  - The light around glowing blocks in new chunks is worked out without the objects the game makes for every block it lights.
  - Reading the mod's own land no longer makes several small objects for each block column.
  - Existing worlds too. No land or light changes: every block comes out the same. The first two also work on the game's own terrain.

## 0.9.90
- Faster chunk generation: the sunlight of new chunks is worked out more than ten times faster inside a chunk column and six to nine times faster across its borders. The game asks for every block and every light level one at a time; the mod reads and writes them 32 at a time, and gives each block its light once. On a test server with 6 world generation threads, chunks were made about 10% faster in all.
  - Every world with the mod, existing ones too, with or without the mod's own terrain. The light comes out the same in every block. On game 1.22 only, a few blocks around the chiselled blocks of ruins are lit differently: the game looked those up in the wrong place near chunk borders, and with several world generation threads at times elsewhere too, which 1.23 has put right.
  - It can be turned off with `FastSunlight` in the mod's settings file. If a game version does not fit, or something fails, the game lights the chunks itself and the log says so.

## 0.9.89
- Inland plains have the climate the world's settings ask for. The game cools the air by 1 °C for every 6 blocks above the sea and adds rain, as if plains stood at sea level, while the mod's inland plains stand some 50 to 80 blocks above it. They came out about 10 °C colder than the climate map says and wetter too, so a hot dry world grew maples and oaks, on its dunes as well. The climate map now makes up for the height of plains. Foothills cool quickly on the way up, and high mountains are as cold as before.
  - This holds for every starting climate, so cool and temperate worlds also get warmer plains than before, with the trees and crops that go with them.
  - The game's climate map ends at 40 °C at sea level, so the very hottest plains more than about 64 blocks up stay a few degrees short.
- Rivers reach salt lakes. In a dry basin without a way to the sea a river used to end where the flat floor began, often a few hundred blocks short of the water. Where the basin holds a salt lake, rivers now cross the floor to it. In a basin without one they still run dry on the floor.
  - Needs a new world for both; worlds whose river settings were locked before 0.9.89 keep their climate and rivers (`PlainsClimate` and `RiversReachSaltLakes`, settings version 81).
- The mod's file is now called `realisticworlds_0.9.89.zip`. Take the old `realisticrivers` zip out of the Mods folder when you put this one in. The mod id stays `realisticrivers`, so worlds and settings carry over.

## 0.9.88
- No more sheer walls of rock and sand along the rivers of hot, dry country, up to 20 blocks high. The steps of dry land's rock and its dunes ended abruptly where a river's valley does, or filled a strip along its edge. Now they fade out towards the river, dunes near a large river end in a slope, and the plains beside a river no longer lie below it. Buttes, mesas and dunes elsewhere stand where they did.
  - Needs a new world; worlds whose river settings were locked before 0.9.88 keep their land, walls included, so new chunks still meet the old ones (`SeamlessDryLand`, settings version 80).

## 0.9.87
- The faster chunks of 0.9.86 and the start-up fix of 0.9.85 in one build. A build of 0.9.86 was handed out without the fix, so this one has a number of its own.

## 0.9.86
- Faster chunk generation on the mod's own land: laying the rock takes a fifth of the time it did. The game's own rock layers, which the plates' rock covered up right after, are no longer made there; the plates' rock is worked out on up to 4 threads, and rows of one rock are laid in one go. On a test server with 6 world generation threads, chunks were made about 10% faster.
  - Existing worlds too. No land changes: every block comes out the same. Where another mod adds a rock to the game's layers, they are made as before.

## 0.9.85
- New worlds no longer log "worldgen has become stuck in an endless loop" while they start. With more than one world generation thread (`MaxWorldgenThreads` in `servermagicnumbers.json`; the game's default is one), the game takes its generator to be stuck when it has had nothing to do for 12 seconds, and planning the first 16 km of rivers takes longer. It then went on without the spawn chunks. Later in the game the same wait, after a teleport to new land for example, stopped the server. The rivers are now planned before the game starts counting. It takes no longer than before, and the loading screen says what it is waiting for.
  - Existing worlds too. No land changes, and a saved world opens as quickly as before.

## 0.9.84
- Mangroves of the Realistic Tree Heights mod stand on this mod's warm coasts. With both mods installed, this one still picks where mangroves stand on its own land, and grows that mod's red and black mangroves there instead of the small ones it builds from kapok: red ones in the water and along the sea's edge, black ones mostly behind them, smaller where the coast is cooler. They stand farther apart than the kapok ones and leave the tidal creeks open. Without that mod nothing changes. Any mod whose trees are called `redmangrove` and `blackmangrove` works the same way.
  - Chunks where this mod picks the places of mangroves are marked, so that the other mod can leave them alone. Versions of Realistic Tree Heights that do not look for the mark yet plant theirs as well.
  - Existing worlds too, in new chunks. No land changes.

## 0.9.83
- Snow follows the temperature on mountainsides. The game works out how much snow falls and melts only at sea level and at the top of the world, and blends the two for every height between, so above a mild coast slopes at -20 °C could stay bare all winter. On the mod's own land snow now builds up and melts by the temperature and the rain at each height, so the snow line climbs in spring and comes down in autumn with the cold.
  - Existing worlds too; the snow changes as time passes. No land changes.

## 0.9.82
- Ground cover and trees stand at the right height above the lower sea of 0.9.81. The game places soil, glacier ice, lake beds and trees by the share of the world's height they lie at, counted from the bottom and meant for a sea at 43% of it. With the sea at block 110 those limits lay much further above the sea: cold country that used to be under snow and ice had bare soil and larches, and trees kept to low ground stood in the hills. They now lie at the same share of the land's height as before. Nothing changes in the temperature, which falls with height as it did.
  - Worlds with the lower sea only. In one started with 0.9.81, new chunks get the corrected ground.

## 0.9.81
- Taller mountains in worlds of the same height. On the mod's own land the sea now stands at block 110 however high the world is, instead of at 43% of its height, and all the height gained goes to the ranges: in a world 384 high the room above the sea grows from 211 to 266 blocks, in one 512 high from 284 to 394. Plains and hills stand about as high above the sea as before. There is as much ground under the sea as in the game's usual world of 256 blocks.
  - Needs a new world; worlds whose river settings were locked before 0.9.81 keep their sea level (`LowSea`, settings version 79).
- The village, the Devastation's tower and Tobias' cave stand on the ground on the mod's own land. The game places them from sea level, and the mod's land is higher there, so the village lay under some 30 blocks of rock and the tower was sunk to its top. They are now raised with the land, and in new worlds the level ground around a story location stays low enough for its buildings to fit under the top of the world (`StoryHeadroom`).
  - Existing worlds too, for each of these places nobody has been near yet. One that has been built already stays where it is.

## 0.9.80
- Rivers leave their ground behind on the mod's own land:
  - Alluvial fans, where streams come out of a range onto flat land, are gravel of the rock the range is made of, bare along the courses floods take and under thin soil elsewhere, with some muddy gravel lower down.
  - Floodplains have deep soil, high fertility soil in patches and most of it near the river, lines of muddy gravel where the river once ran, and beds of clay. Older plains of river fill have gravel under their soil.
  - The clay is the game's red clay at any height and its blue clay on floodplains near sea level. Fire clay stays where the game puts it, with black coal, anthracite and bauxite. Clays of other mods turn up as well, with nothing to set up: the mod reads the clay deposits every mod brings, and keeps the climate, heights and rarity each asks for. `/rw clays` lists them.
- Cold lowlands have permafrost. Where the mean temperature is below about -1 °C the ground a few blocks down is frozen in patches, and below about -7 °C everywhere, with ice in it. On level ground the frost sorts the surface into polygons bordered by muddy troughs over wedges of ice, or by stones where it is dry, and here and there a pingo stands, a round hill with a core of ice.
  - New block: frozen soil. It is slow to dig, grows nothing and yields low fertility soil. It keeps the frosted look the game gives open ground in winter, underground and in summer too.
- `/rw goto` also finds `fan`, `floodplain`, `claybed`, `permafrost` and `pingo`, and `/rw here` tells what the ground is.
  - Needs a new world; worlds whose river settings were locked before 0.9.80 keep their ground (`RiverSoils` and `Permafrost`, settings version 78).

## 0.9.79
- No more straight-edged blocks of land, up to 20 blocks high, beside mountain valleys, and no more level plains around mountain lakes where a slope should run down to the shore. Gullies were cut deeper than the stream or lake they run into, except right beside a stream, where the ground was left standing. Now they end at the level of the water they drain to.
  - Needs a new world; worlds whose river settings were locked before 0.9.79 keep their land (`GulliesEndAtWater`, settings version 77).

## 0.9.78
- Mountainsides no longer have straight steps in them. The gullies cut into high ranges since 0.9.74 broke off along straight lines every 260 blocks (finer ones every 117), so steep country looked as if it were put together from large squares. They now run on without a break.
  - Needs a new world; worlds whose river settings were locked before 0.9.78 keep their land, steps included, so new chunks still meet the old ones (`SeamlessGullies`, settings version 76).

## 0.9.77
- Closing the game while new land is being made no longer leaves chunks without rivers. When planning the rivers of a new area took more than 10 seconds at that moment, the game saved the chunk being made as it was: without its rivers, with only a rough shape, or as a flat square at sea level, for good. Now such a chunk is left out of the save and made properly the next time the world is played. Chunks already saved that way stay as they are.

## 0.9.76
- The mod is now called Realistic World, as it shapes far more than rivers. Existing worlds and settings carry on as they are: the mod id (`realisticrivers`), the zip's file name, `ModConfig/realisticrivers.json` and the `VintagestoryData/RealisticRivers` folder keep their names.
- Every command starts with `/rw` instead of `/realisticrivers`, for example `/rw worldmap` or `/rw goto mountain`. The words after it are the same, and the old command is gone.
- New: `/rw goto ocean` takes you to the edge of the sea nearest to you.

## 0.9.75
- Mountain chains deep inside a continent. Far from the sea all land used to rise at a third of the speed it has at the coast, ranges too, so a world with much land and little sea had only broad, low hill country. Now a range stands wherever two plates push together, as high inland as near the coast, and only the land between the ranges stays low. The rain follows them.
- Broad tops of high ranges are cut deeper, so fewer of them stay smooth.
  - Needs a new world; worlds whose river settings were locked before 0.9.75 keep their land (`BoldRanges`, settings version 75, land cache letter n).
- Stopping the game while a world map export runs no longer logs an error about a disposed object.

## 0.9.74
- Mountain ranges look like mountains: steep flanks cut by gullies with sharp spurs between them, and narrow crests that rise and fall between peaks and saddles. High ground used to be pressed against the top of the world into smooth, broad, icy tables. Peaks may now stand up to 8 blocks under the top of the world instead of 16.
- Taller worlds have taller mountains, not higher plains. Above a world height of 384 the added room goes to the ranges; plains and hills keep their height above the sea, so they are no colder.
- Land far inland stands lower, so it is no longer much colder than its climate. Hills and mountains were made taller by raising all higher ground, plains far from the sea too, and the game's air cools by 1 °C every 6.4 blocks. Now ordinary inland ground keeps about its height and only the hills and ranges above it are raised.
  - All of this needs a new world; worlds whose river settings were locked before 0.9.73 keep their land (`GentleHeights`, settings version 74, land cache letter q).

## 0.9.71
- Black willows grow along rivers on game 1.23, where they stand in nature: at the water's edge and on the low ground floods reach, and in groups in swamps, in cool to warm climates (mean 1 to 23 °C). Game 1.22 has no willow and keeps the trees it has.
- Riverside trees stand in order from the water, on 1.22 too. River birch and other birches grow right down to it, while oak and walnut, which stand floods less well, are commoner on the drier ground behind and above.
  - Needs a new world; worlds whose river settings were locked before 0.9.71 keep their mix of trees (`TreesByWater`, settings version 73; the land itself is unchanged).

## 0.9.70
- The rock you mine follows the plates on the mod's own land. The game laid its rock in patches that had nothing to do with the land above; now rock and landscape come from the same place:
  - Mountain cores are granite, with slate and phyllite around it and slivers of old sea floor (peridotite, basalt) where the plates met.
  - The flanks of ranges are folded: hard beds (sandstone, limestone, conglomerate, chert) and soft beds (shale, claystone, slate) come to the surface as stripes along the range, on the same bands the land was already worn on.
  - Inland, flat beds of limestone, chalk, sandstone and shale lie on old granite, and here and there the old shield is bare, with a rare kimberlite pipe.
  - Rifts and coastal plains are filled with sandstone, shale, claystone and conglomerate. Volcanic arcs stand on andesite and basalt, and ocean islands on basalt.
- Ores go with the rock and the plates. Copper and silver are richest at volcanic arcs, gold, tin and bismuth in mountain cores, coal, lead and zinc in folded belts, iron, chromium, nickel and diamonds on old shields, salt and borax in rifts. Elsewhere each is scarcer, but never missing. The prospecting pick reads all of it, and ores and rock other mods add keep their own places.
- New command `/realisticrivers rocks`: what lies under you and which ores are commoner or rarer here. `/realisticrivers goto` also finds `rangecore`, `foldbelt`, `riftbasin`, `shield` and `volcanicarc`.
- `/realisticrivers here` and `verify` predict the rock of such worlds rightly.
  - Needs a new world; worlds whose river settings were locked before 0.9.70 keep the game's rock and ores (`PlateStrata`, settings version 72; the land itself is unchanged).

## 0.9.69
- Large rivers no longer run into each other head-on and stop. Rivers are planned in 16 km tiles, and each tile used to decide for itself where its water leaves. On wide flat land neighbouring tiles picked opposite ways, so two rivers of hundreds of square kilometres could flow towards each other and both end there. Now one map of the way to the sea, worked out over hundreds of kilometres, tells every tile which way its water goes.
- Rivers keep growing until they reach the sea instead of fading out where tiles disagreed, so the largest are larger than before.
- A river enters a tile at the level it reached upstream, so it no longer meets itself at a step.
- Rivers go around a lake that stands above their valley where they can, instead of standing above the land for kilometres to reach it.
- Planning a river tile could take over a minute instead of a few seconds in rare places, because two pieces of land in use at once kept pushing each other out of memory. The oldest pieces go first now, in every world.
- On land without a low way out to the sea a large river still cuts a gorge through the higher ground, and in some worlds there are more of these than before.
  - Needs a new world; worlds whose river settings were locked before 0.9.69 keep their rivers (`SharedFlow`, settings version 71; the land itself is unchanged).

## 0.9.68
- No more square patches of land in lakes. Where the ground beside a lake lay a fraction of a block under its water, some 64-block squares were flooded and others stayed dry, with dead straight edges between them and thin slivers of land around them. That ground now stands at the lake's level, so shores follow the shape of the land.
- Rivers no longer cut their valleys below the level of a lake right at its shore, which left a wall of water up to 13 blocks high beside the lower land. A valley leaving a lake now starts at the lake's level and deepens on the way down.
  - Needs a new world; worlds whose river settings were locked before 0.9.68 keep their shores (`LevelShores`, settings version 70, land cache letter k).

## 0.9.67
- Lakes no longer stand as a wall of water along the coast or on top of sandbars. The mod levelled lakes on its own land before the ocean map laid the sea over it, so a lake could take its level from a ridge that then lay under the sea. In one world a lake several kilometres long stood 6 blocks above the sea beside it, with only a low strip of sand between them. Now the sea is taken off first, and a lake near the coast stands no higher than the land that stays dry between it and the open water. Where no such land is left there is a low coastal plain instead.
  - Lakes away from the coast are the same as before.
  - Needs a new world; worlds whose river settings were locked before 0.9.67 keep their lakes (`CoastalRims`, settings version 69, land cache letter v).

## 0.9.66
- Rivers, ridges and plains carry on across the joins between the 61 km regions the land is made in. Each region used to be worked out on its own, as if lowland lay all around it, so far from the sea its hills and valleys often did not match its neighbour's. Now all of them start from one coarse map of the land for hundreds of kilometres around.
- High mountains have peaks and ridges again. The highest land was pressed flat just under the height limit, a tenth of all land in one test area of high ranges. Heights are now eased towards the limit so that summits, ridges and valleys keep their differences; the highest ground is somewhat lower for it.
- Mountain ranges bend at several sizes instead of running nearly straight for ten kilometres and more, and rock strength varies more from place to place, so valleys and crests bend around harder rock.
  - Needs a new world; worlds whose river settings were locked before 0.9.66 keep their land (`RegionalLand` and `KeenPeaks`, settings version 68, land cache letter j).
- The loading screen says that the land is being made while a new world looks for its spawn, instead of standing still for several seconds.
- If another mod also shapes the land in a world with the mod's own land, the server log and `/realisticrivers status` name it.

## 0.9.65
- The world creation screen has three new choices under World generation: Land shape (realistic land or the game's terrain), Rivers and Volcanoes (none, few, normal or many). Turning on the mod's own land no longer means editing a file. Left alone, each follows the mod's settings file as before.
- Making the land costs about a third of what it did per chunk column where dry land or wetlands are near (20 ms before, 6 ms now, on the same test world and machine). The land is the same.
  - Look-ups in the mod's caches searched long lists, because neighbouring places shared the same few hash values.
  - Chunk columns that may hold wetlands were read twice.
- Fewer pauses while memory is cleaned up: making land hands the game about a third of the short-lived memory it did (4.9 GB instead of 14.9 GB for 625 chunk columns and the land around them).

## 0.9.64
- No more long lighting stalls over cave lava. The game worked out the light around each lava block again for every lava block near it, so a lava floor could hold up all chunk generation for seconds. The mod now lights each chunk column's lava in one pass, with the same result. This helps every world, with or without the mod's own terrain, and can be turned off (`FastLavaLight`).
- Waterfalls over cliffs have a plunge pool at their foot, 2 to 7 blocks deep and a little wider than the river. `/realisticrivers goto waterfall` takes you to the nearest.
  - Needs a new world; worlds whose river settings were locked before 0.9.64 keep their river beds (`PlungePools`, settings version 67; built land is unchanged).

## 0.9.63
- Hill country far inland. On large continents most land more than about 10 km from the sea was plain, so how hilly a world felt depended on where its seed put you. Now broad uplands stand between the plains, about 13 km apart, as old hill country does inside real continents. Plains stay between them, and land near the coast does not change.
  - Needs a new world; worlds whose river settings were locked before 0.9.63 keep their plains (`InlandUplands`, settings version 66, land cache letter p).

## 0.9.62
- Lakes above sea level have rounded shores with bays and headlands. On flat land they used to end where the land draining into them ended, which gave straight shores at 45 degrees, sharp corners and thin straight walls between neighbouring lakes. Now their beds shallow out towards that edge. Where hills hold the water the shore still follows the land. Salt lakes and dry lake beds change the same way.
  - Lakes on flat land are somewhat smaller, and streams near them can take other ways.
  - Needs a new world; worlds whose river settings were locked before 0.9.62 keep their lakes (`RoundLakes`, settings version 65, land cache letter u).

## 0.9.61
- The land kept on disk no longer grows without end. When a world is opened, the land of the worlds not opened for longest is cleared until all of it takes at most 500 MB (new setting `LandCacheLimitMB`). It is only a cache: a cleared world's land is built again, the same, when it is opened.
- The mod now states that it needs game version 1.22.7 or newer; before, it said any version would do. Older versions of the game refuse it with a clear message.
- The README describes what the mod does today, with every command and setting.
- The code is under the MIT licence.
- Existing worlds and new land are unchanged.

## 0.9.60
- `/realisticrivers worldmap` also maps the trees that really stand in the saved land. Nothing about where trees grow changes, and no new world is needed.
  - `..._trees.csv` lists every tree: position, ground height, height, crown width, trunk size, wood, leaves, the ground and water it stands in, and the temperature, rainfall, forest density and fertility there. `..._trees.png` draws each crown, coloured by height.
  - The report counts trees by wood, and gives trees per chunk and their median height by temperature, rainfall, forest density and height above sea. The CSV of every 16 blocks gains `trees`, `tallest_tree` and `forest_density`.
  - Trees are told apart by following each trunk up from the ground into its branches and leaves, so crowns that touch are still counted as separate trees. Logs placed by players do not count; every bamboo stalk does. Trees of the same wood can only be told apart by their leaves.
- Fixed: the world map failed with an error, writing only its pictures, in worlds on the game's own terrain.

## 0.9.59
- Three fixes for new worlds; worlds whose river settings were locked before 0.9.59 keep their land, rivers and plants (settings version 64; built land is unchanged, so no land cache letter).
  - Less standing water on flat plains (`CalmFlats`). The land's small ridges, up to 3 blocks high, also stood on flat ground, where they closed off shallow hollows that filled with water. They now stand on slopes only, growing in between a slope of 4 and 12 in 100. In test squares of 1 km on flat land, closed hollows went from as much as 20% of the ground to at most 6%, and none is deeper than 1 block (3 before).
  - Fewer dry swallow holes in limestone country (`WideSwallows`). On gentle land the river plan often missed the shallow valley that leads to a hole, or ran a larger river past it, so nothing fell in. The plan now leads each of these streams down its own valley to its hole, and a larger river that passes a hole (up to 24 km²) vanishes in it too and comes back up at its spring. In a test world with 21 of these holes in one 16 km tile, 18 take a river (11 before); holes where a river larger than that passes can still stay dry.
  - Open beaches without trees (`BareBeaches`). The game's own trees and shrubs no longer grow on beaches and barrier islands; dunes and the land behind keep theirs, and shells, driftwood and other small plants stay on the beach.
- Test runs have a `swallow` target, which checks which swallow holes a river ends in, and the plant report counts trees on beaches.

## 0.9.58
- Deeper rivers. At real-world depths nearly every river was one block deep, however wide. Now depth follows the width too: 2 blocks from about 6 blocks wide, 3 from about 15, 4 from about 30, and about a block more in bends. Narrow streams stay 1 deep, with pools of 2 in their bends; braided side channels stay 1 deep. On one test tile of 16 km with large rivers, the share of river length only 1 block deep went from 85% to 28%, and the share of river surface with 2 or more blocks of water from 33% to 83%.
  - Only the beds are cut deeper: courses, widths and water levels are the same. `RiverDepthScale` still multiplies the depths.
  - Needs a new world; worlds whose river settings were locked before 0.9.58 keep their depths (`FullerRivers`, settings version 63; built land is unchanged, so no land cache letter).

## 0.9.57
- Failures no longer damage a world for good. The game saves a chunk column whatever happened while it was made, so each of these left a lasting mark. Land and rivers that build normally are unchanged, and no new world is needed.
  - A river plan or a piece of land that fails to build is tried again: up to three times at once, then again after a pause (30 seconds, doubling). Before, one error was remembered until the server restarted, so a whole 16 km tile generated without rivers. The same goes for coasts, volcanoes, scarps and valleys.
  - A chunk column whose land still cannot be built gets the land's rough shape, or the ground of the columns beside it, or at worst plain ground at sea level. Before, it stayed empty from top to bottom.
  - The server log names each 512-block area where this happened (before, only the first three chunks), and players get one message a session.
  - Worlds last played with a newer version of the mod are not opened. New land there would be made without the settings this version does not know. Versions before 0.9.57 have no such check.
  - A second copy of each world's locked river settings is kept in the save, and used if the first cannot be read. With both unreadable, the world is not opened; before, the mod config's settings silently took their place.
  - Worlds on the mod's own terrain are not opened when the game's terrain step is missing (another mod may have replaced it); before, they went on with the game's terrain, with cliffs at the join. A new world in that case is locked to the game's terrain.
  - Turning `OwnTerrain` on no longer gives the mod's own land to a world that was started without the mod.
  - New setting `OpenMismatchedWorlds` (off) opens a refused world anyway.

## 0.9.56
- Denser trees along rivers and on valley floors, most of all in dry country, where woodland now follows the water through open land. On a 28-block-wide river through dry country in one test world, trees within 15 blocks of the water went from 1.5 to 14.5 per chunk of land, and the land away from rivers kept exactly the trees it had. Works on the game's own terrain too. Needs a new world; worlds whose river settings were locked before 0.9.56 keep the game's forests (`RiversideForest`, settings version 62).
  - The strip is wider along bigger rivers (up to about 110 blocks) and ends where the ground rises out of the river's reach. Valleys with streams too small to be planned rivers get trees on their floors, more the more land drains through them (mod's own terrain).
  - In dry country the strip's sand and gravel turns to grassy soil with tall grass, and reeds stand in places at the water's edge.
  - The game has no willows or poplars, so its nearest trees stand in: birch and larch in the cold, river birch, oak and walnut in mild country, cypress and acacia where it is hot and dry, kapok in the wet tropics.
- Dune grass and coast plants, on the mod's own terrain. The waves' reach stays bare; above it come scattered tufts, thick dune grass on the dunes, then grass mixed with heather, gorse and low shrubs. Barrier islands carry dune grass on their crests, and cliff tops facing the sea carry heath. Dry coasts are thinner, and very cold ones bare. Dune grass is a new block in two heights that bends in the wind and collects snow. Needs a new world (`CoastPlants`, settings version 62).
- `/realisticrivers plants` maps and counts what grows around you, and `/realisticrivers goto riverside|coastdunes` finds a river through dry country or the nearest coastal dunes.

## 0.9.55
- Wetlands on the mod's own terrain. Needs a new world; worlds whose river settings were locked before 0.9.55 keep their land (`WetGround`, settings version 61; built land and rivers are unchanged, so no land cache letter).
  - Swamps and marshes on flat valley floors beside rivers and on wet lowland, where the mean temperature is above about 5 °C: shallow pools between wet ground. Swamps are wooded with bald cypress (from about 13 °C) or river birch; marshes are open, with reeds, bulrushes, sedge and water lilies, and papyrus where it is hot.
  - Fens on colder valley floors: sedge and grass on thin peat.
  - Bogs on flat ground between rivers where it is cool and wet, most of them where the ice-age ice lay: up to 6 blocks of peat with small dark pools, heather, cranberries, cloudberries and a few stunted trees.
  - Salt marshes on coasts sheltered from the waves (bays, estuaries, behind barrier islands): grass level with the sea, cut by winding tidal creeks. Where it is about 20 °C or warmer at sea level, mangroves grow there instead: trees on stilt roots in shallow water, built from the game's kapok wood.
  - Pools are dug only where the ground around them holds the water, and wetlands keep off rivers, lakes, ponds, structures, volcanoes, scarps and dry land. The game's own trees and plants stay off them.
  - `/realisticrivers goto swamp|marsh|fen|bog|saltmarsh|mangrove` finds the nearest of each, and `/realisticrivers here` says which wetland you are in.

## 0.9.54
- Rivers make landforms of their own: gorges, braided reaches and oxbow lakes. Needs a new world; worlds whose river settings were locked before 0.9.54 keep their rivers (`RiverLandforms`, settings version 60; built land is unchanged, so no land cache letter).
  - Gorges: where a river falls quickly, the drop is gathered into a waterfall that has worn its way upstream, with a plunge pool under it and a narrow, deeper channel between steep walls below it, up to about 1 km long. Falls of 12 blocks or more sometimes come in two steps. Side streams drop into the gorge over its edge.
  - Braided reaches: a river of 5 km² or more that runs steeply over a wide valley floor splits into two to four shallow side channels that part and join again between gravel bars. Older bars stand a block higher and are grown over.
  - Oxbow lakes: beside lowland rivers, horseshoe or crescent lakes of still water, 2 to 4 blocks deep, where the river has left an old bend.
  - None of them is laid within 128 blocks of the edge of a 16 km planning tile, so rivers still meet there.
  - `/realisticrivers goto gorge|braided|oxbow` finds the nearest of each (up to 32 km), and `/realisticrivers here` says when you are on a gravel bar or in an oxbow lake.

## 0.9.53
- Rain follows the land on the mod's own terrain. The game's own rain is random for every 512 blocks, whatever the land; now one prevailing wind for each world (the one that shapes the dunes) picks up moisture over the sea and carries it inland. Coasts it blows onto are wet, the windward sides of ranges are the wettest, the land behind them lies in a dry rain shadow, and it grows drier away from the sea. A quarter of the game's own noise stays on top, for patches of wetter and drier ground, and the game's precipitation setting still counts. Because the game's climate map carries it, soil, grass, forests, crops, weather, deserts and river sizes all follow. Needs a new world; worlds whose river settings were locked before 0.9.53 keep the game's rain (`LandRain`, settings version 59, land cache letter `o`).
  - Dry landforms (mesas, dunes, salt lakes) now gather in whole dry regions, mostly behind ranges, instead of following rain that changed every few hundred blocks.
  - A river that enters a 16 km tile is sized by the rain over its whole basin, not by the rain where it enters, so a river from wet mountains keeps its size in a desert.
  - `/realisticrivers rain` tells how much rain falls where you stand, how far the sea is and where the wind comes from; `/realisticrivers goto wetcoast|rainshadow` finds the nearest of each (up to 64 km).

## 0.9.52
- Limestone country (karst) on the mod's own terrain, in patches on coastal plains, old continental interiors and folded ranges where the climate is not dry. Needs a new world; worlds whose river settings were locked before 0.9.52 keep their land and rivers (`KarstLandforms`, settings version 58; built land is unchanged, so no land cache letter).
  - Its rock is laid as limestone down to 48 blocks, whatever rock layer the game has there.
  - Sinkholes: bowls 4 to 16 blocks deep and up to about 90 across, in clusters, some with a rocky rim and some holding a pond; and wider, shallow hollows where many have run together. All have sloping sides and keep off streams, lakes, volcanoes and scarps.
  - Sinking streams: some streams draining 0.9 to 5 km² fall into a swallow hole at the end of their valley. The valley below is dry for a few hundred blocks to about 2 km, and the water comes back up at a spring farther down. Where the river plan runs a stream past a swallow hole instead of into it, the hole stands as a dry hollow.
  - Few small streams: on limestone, rivers start only from basins of 0.3 km² or more.
  - Limestone towers 10 to 40 blocks high (in a world 256 high) in crowds where it is warm, from about 15 °C at sea level; also in shallow sea. Rounder cones on higher ground.
  - `/realisticrivers goto sinkhole|tower|swallowhole|spring` finds the nearest of each, and `/realisticrivers here` says whether you are in limestone country and on which of its landforms.

## 0.9.51
- Rivers no longer cut through high lakes far below their surface. Where the ocean map reached in under high land, the river planner took that land for sea and did not see the lake on it, so rivers were planned along the lake's floor (68 blocks under the surface in one world). Strips of filled land then lined each river through the lake, and a deep dry pit or gorge led out of it. Land above the sea now never counts as sea, so rivers cross such lakes at their surface. As a safeguard, a river that still ends up under a lake leaves the lake alone, and a channel that clips a higher lake's edge no longer leaves lake water hanging over it. Needs a new world; worlds whose river settings were locked before 0.9.51 keep their rivers (`WholeLakes`, settings version 57).

## 0.9.50
- Cold land is no longer flat and drowned. Where it is about 4 °C or colder at sea level, the ice-age snow line lay at or below sea level, so glaciers covered all the lowland and cut it down towards the sea floor any distance inland: in one world three quarters of a 27 km square was under water or within 5 blocks of sea level. The snow line now stays on the hills however cold it is (about 33 blocks above the sea in a world 384 high), and glaciers cut below sea level only near the open sea: fully within 3 km of it, not at all beyond 9 km. Cold coasts keep their fjords. Needs a new world; worlds whose river settings were locked before 0.9.50 keep their land (`SpareLowland`, settings version 56, land cache letter `i`).

## 0.9.49
- No more flat plateaus with straight, blocky edges in once-glaciated land. A hanging valley's floor was raised to stand above the main valley together with everything draining into it, even where the ridges around it were lower than the raised floor, so on gentle high land whole small basins stood up as walled plateaus (up to a quarter of the land in the worst test area). A side valley now hangs only as high as its ridges hold it, and valleys without high enough ridges are left alone, so hanging valleys are rarer. Needs a new world; worlds whose river settings were locked before 0.9.49 keep their land (`ConfinedHangs`, settings version 55, land cache letter `h`).

## 0.9.48
- Fault scarps, cuestas and escarpments on the mod's own terrain: long steps in the land with a steep face on one side and a gentle slope away on the other. Needs a new world; worlds whose river settings were locked before 0.9.48 keep their land (`Escarpments`, settings version 54, land cache letter `f`).
  - Fault scarps run nearly straight for 4 to 10 km along both sides of rifts and along the feet of ranges, highest in the middle and dying out at both ends.
  - Cuestas are the edges of gently tilted hard rock layers on coastal plains and old continental interiors: winding faces with bays and headlands, one to three in a row, each sloping gently down behind.
  - Escarpments are the tallest and longest (up to 15 km): the edge of high inland country, looking out towards the coast from 4.5 to 15 km inland.
  - Streams draining 1.5 km² or more keep their beds and leave through gaps and gorges in the face; smaller ones cut down over it. No lake lies across a face.
  - The faces of cuestas and escarpments show beds of sandstone, limestone, claystone and shale.
  - `/realisticrivers goto faultscarp|cuesta|escarpment` finds the nearest of each.

## 0.9.47
- Faster chunk generation.
  - The mod's own terrain step reads each chunk column's land on a few threads side by side (a quarter of the logical processors, at most 4). With the game's multi-threaded world generation on (`MaxWorldgenThreads` in `servermagicnumbers.json`, 1 by default), each generation stage runs on its own thread and the terrain stage is the slowest, so this shortens the whole pipeline.
  - Cave lava only under volcano vents: the game lays lava floors in caves where geologic activity is 88 or more and lights every lava block while the chunk is made. 0.9.46 kept that heat to each volcano's middle (out to 0.6 of its radius), but a large young shield's middle is still about 2.4 km across, and relighting its lava took 10 to 15 s per chunk column in game. The lava heat now reaches at most about 220 blocks from a volcano's centre (full out to 96). Needs a new world (settings version 53, `VolcanoVentLava`); worlds locked before keep lava under the whole middle.
- The gameplay profile names the world's worldgen seed (the one typed in the new-world screen), not the game's second, random seed.

## 0.9.46
- Shorter pauses in new land, from the two causes the 0.9.45 profiler found in game.
  - River plans: chunk generation waited up to 19 s for the river plan of a 16 km tile. Plans are made one at a time, and a tile on the "stitched" half of the checkerboard needs its four neighbours' plans first, so a chunk could wait behind plans started ahead of players and then for five plans in a row. Plans something is waiting for (and the neighbours they need) now go first, and tiles are planned farther ahead: within 3 km of each player instead of 2 km, and the tile 6 km ahead of the way they are moving.
  - Volcano lava: the game lays lava floors in caves at the bottom of the world wherever its geologic activity is 88 or more, and lights every lava block while the chunk is made; in game this took up to 1.3 s per chunk column (11,000 lava light updates in 5 minutes) and up to 12 s in another world. The mod raised that activity to up to 230 over a wide ring around each volcano, so its hot springs gathered there. Activity high enough for lava and hot springs is now kept to the middle of each volcano (full out to 0.3 of its radius, gone by 0.6); the ground around stays just below. Needs a new world (settings version 52, `VolcanoLavaCore`); worlds locked before keep the wide hot ground.

## 0.9.45
- The gameplay profiler splits the game's lighting step, which can hold up new land for seconds, into its two parts: sunlight, and the light of glowing blocks placed earlier (such as the lava the game's caves lay at the bottom of the world where its geologic activity is high). It counts those light updates by block, and lists the slowest parts with their chunk, position and the geologic activity there. Only times and counts; the game's lighting is unchanged. Also in the terrain test report.

## 0.9.44
- River shapes from the first look at 0.9.43 in game. Needs a new world; worlds whose river settings were locked before keep their rivers (settings version 51).
  - Bends are irregular (`IrregularBends`): a river's bend spacing now wanders about a third either way along its length, as real meander trains do, and bends lean up- or downstream by varying amounts. Small streams' wander varies more in length, adds a second swing on top, and has quieter, nearly straight stretches. Rivers no longer zigzag at one steady rhythm.
  - Long straight channels beside lakes and the sea are gone (`TidyCourses`). 0.9.43 cut every stretch of land on a river's course through water. Where the course ran along a shore, the land beside the water became a long straight channel that only joined the water far downstream. Only short crossings, up to 96 blocks, are cut now. A loose end led downhill after tile stitching follows a smoothed path instead of straight lines between 64-block cells.
  - River mouths reach the water (`TidyCourses`). A river's last stretch to the sea was traced in a straight line to where the plan's land ends, but on the mod's own land the waves then build beaches, barriers and lagoon shores up to a couple of hundred blocks further out, so rivers could stop on a flat beach plain short of the sea (two parallel rivers seen this way). Mouths are now traced over the land as finally shaped, swing gently instead of running straight, and their whole last stretch is cut down to the water.

## 0.9.43
- Rivers no longer break apart. Needs a new world; worlds whose river settings were locked before 0.9.43 keep their rivers (settings version 50).
  - Where a river's course runs between two stretches of the same lake or sea less than about 320 blocks apart, the land between them was left uncut, so the river stopped at the water's edge and started again beyond it (the gaps seen since 0.9.20 beside ponds and lakes). That land is now cut through at the water's level (`WholeRivers`). On test land this took tiles from up to 35 such gaps to none.
  - Where a river still ended on dry land after its 16 km tile was stitched to its neighbours (the two tiles' plans disagreeing about where it runs), it is now led on to the nearest river within 1 km that stands no higher, or else down the tile's own drainage until it meets one or reaches water. Test tiles went from 1 to 4 such loose ends to 0 to 2; the rest sit beside raised lakes.
- On the mod's own land, rivers are sized by their whole basin (`WholeBasins`). Each tile was planned with only the land of the tile and 4 km around it, so a river started small again in every tile and none drained more than about 250 km². The land around each tile, 48 km each way, is now routed on the wide layer, and the drainage flowing in is added where it crosses into the tile, joining the first stream inside that leads in. A river crossing several tiles grows as it goes: where a large basin drains through a test tile, its biggest river went from about 450 to about 1,250 km². Planning a tile reads the wide layer that far out, about 3 to 6 seconds more the first time.
- New config setting `RiverDepthScale` (config version 10): multiplies every river's depth, 1 (real-world depth, the default) to 4. Locked into each new world.
- Deep reaches in gorges (`GorgePools`): where a river draining 20 km² or more runs between rock walls (at least 6 blocks above the water at the channel's edge on both sides, 10 a little further out), it runs narrower and deeper through the gap, keeping its cross-section, up to 4 times its usual depth the higher the walls. Bedrock canyons scour such pools in real rivers (Fraser River canyon pools 3 to 4 times the depth between them; the Congo's lower canyon over 200 m deep). The walls beside such a channel are kept steep instead of being cut back to a walkable bank.

## 0.9.42
- Dry land on the mod's own terrain. How dry a place is comes from the game's own rain map (and its warmth: hot land is drier for the same rain), so deserts lie where the game's climate puts them. Needs a new world; worlds whose river settings were locked before 0.9.42 keep their land (`AridLandforms`, settings version 49, land cache letter `a`).
  - Wear follows the rain: in the land's simulation dry cells give less water to the streams, so dry land keeps steeper, sharper relief, its valleys are narrower and steeper-sided (canyons where big streams cross high dry land), and bigger alluvial fans spread at dry range fronts.
  - Mesas and buttes: where the rock lies in flat layers (old continental interiors, rifts, coastal plains, from the plates' rock map), dry land is stepped into flat benches and cliffs with scree slopes under them, and remnants of the upper layers stand as mesas and buttes. The rock of those steps is laid in beds of sandstone, claystone, shale and conglomerate under sandstone or limestone caps (new pass after the volcanic rock).
  - Dune seas on the driest warm lowlands: transverse ridges, crescent barchans where sand is short, long linear dunes elsewhere, all lined up with one prevailing wind per world, 3 to 20 blocks high and laid in sand. Streams' floodplains stay clear of them.
  - Closed basins: in dry land some hollows are dug behind sills so that their water never reaches the sea. Rivers end there. A basin with enough inflow holds a salt lake (salt water), the rest a flat dry playa with a pale crust.
  - `/realisticrivers goto mesa|butte|canyon|dune|playa|saltlake` finds the nearest of each.

## 0.9.40
- New chunks on the mod's own land wait less for the land to be built. The land is built in 16 km tiles, each taking 1 to 2 seconds, and until now a tile was built only when the first chunk column on it was generated, so chunk generation stopped meanwhile and new land was slow to appear. Every 2 seconds the land within 2 km of each player, and 4 km ahead of the way they are moving, is now built in the background if it is missing. The land is the same; it is only built sooner.
- The mod's background work (land builds, river planning, the spawn search) no longer crowds out the game's own threads. Parallel parts of land builds ran at normal priority with no cap, and builds side by side multiplied that, so they could take every core from chunk generation and from the client's render thread on the same computer. Each loop now uses at most `PlannerThreads` threads (half the logical processors when 0), all below normal priority: free cores are still used, but the game comes first whenever it needs one.
- The gameplay profiler's report gives each world generation step's slowest call and how many calls took 100 ms or more (mostly chunk columns waiting for land or a river tile), and the server timeline has four new columns: land builds finished and their seconds, and such waits and their seconds.

## 0.9.39
- The gameplay profiler no longer stops a world from loading when `ProfileGameplay` is on. It switched on the game's frame profiler in the middle of the server's first tick, and the game then failed to end that tick ("Exception thrown by server during startup"). It now begins a fresh profiled tick when it switches the game's profiler on, as the game's own `/debug logticks` does.

## 0.9.38
- Gameplay profiler, to find what makes generation slow and what makes the game lag or stutter while playing. `/realisticrivers profile start` begins recording, `stop` saves the report, `save` saves it so far; the new `ProfileGameplay` setting records from the moment every world loads (config version 9). It records:
  - every server tick, with the slow ones (50 ms or more) broken down by the game's own frame profiler into what they spent their time on, so the report lists the sections behind the lag, the slowest ticks one by one, and the time no section accounts for;
  - every render frame on each player's computer the same way (stutter), leaving out frames while the game is paused;
  - garbage collection pauses and memory allocated, and how many slow ticks and frames had a full collection in them;
  - chunk generation: columns loaded and generated, the longest generation queue, the river planner's and the own land's build times, and with `ProfileGameplay` on as the world loads, the time of every world generation step, the game's and this mod's, with this mod's share.
  Reports go to `RealisticRivers/profile/` in the game's data folder: `<time>_server.txt` and `_client.txt` with a `.csv` timeline every 10 seconds each, saved every 5 minutes and when the world closes. Nothing is recorded or changed while the profiler is off.

## 0.9.37
- Brings back 0.9.35's glacial landforms (cirques, hanging valleys, moraines, drumlins and eskers), which the 0.9.36 merge left out, so the mod builds again. Worlds whose river settings were locked by 0.9.36 (settings version 47) keep their land without them; 0.9.35's worlds (46) keep them (settings version 48).

## 0.9.36
- Lakes on the mod's own land slope down to their deepest point instead of lying flat on a floor just above sea level. A basin is dug in proportion to the glacier or valley that made it, and lakes standing a few dozen blocks above the sea were often dug deeper than the room down to the sea, so their beds were cut off flat at sea level (in a world map of a played world, two thirds of the lake water deeper than 8 blocks lay on a floor at sea level, 21 to 30 blocks under the surface, with steep sides). Such a basin now keeps its shallows as dug and draws its deeper parts together, so only its deepest point reaches the floor and the bed slopes down to it. Lakes the land's settling left flat (it holds ground at sea level where erosion would cut lower, so a lake standing in such a hollow was a tub 20 to 30 blocks deep with a flat floor) are shaped as bowls: the bed may lie no lower than a curve falling from the shore to the lake's middle, the point farthest from the shore, where it reaches the floor. Shores stay where they were. Changes the built land (land cache letter `b`); worlds whose river settings were locked before 0.9.36 keep their flat floors (`LakeBowls`, settings version 47; 46 is 0.9.35's).
- Story locations beside or in a lake on the mod's own land no longer leave dry pits around them. The game asks for level land around each story location, and the mod levels it to the land's height at the location's centre, easing back to the land around over 96 blocks. That ring was made dry wherever it was eased down into a lake, leaving pits up to 30 blocks below the lake's surface along an arc, and a location centred in a lake was levelled to the lake floor. The lake now keeps its water over the easing ring, and a location in a lake is levelled at least to the lake's surface; the location itself stays dry. Worlds whose river settings were locked before 0.9.36 keep the old levelling (`StoryShores`, settings version 47).
- The world map names the seed the world's terrain is made from (on game 1.23 a save keeps a second, random seed, which the map printed before).
- Includes 0.9.34 (PR 36) and 0.9.35 (PR 37).

## 0.9.35
- The smaller landforms of the ice age on the mod's own land, where its glaciers were (cold mountains, and in cold climates the lowlands too). Until now the glaciers only carved U-shaped troughs and fjords.
  - Cirques: at the head of each glacier a bowl about 800 blocks across is dug into the mountain, a steep curved headwall under the ridges and a floor below the lip at its mouth, so most hold a small tarn lake. Neighbouring cirques leave sharp ridges between them. Offline the deepest cut is about 70 blocks, and tarns are about 5 to 30 blocks deep.
  - Hanging valleys: a main glacier was much thicker than the side glaciers and streams that joined it and cut its trough deeper, so side valleys now end at a lip a step above the trough's floor (offline about 6 to 20 blocks), their floors running gently down to it. Rivers fall over the lip into the trough as waterfalls.
  - Moraines: ridges of rubble along the edge of the ice where it lay below the snow line: across valley floors where a glacier ended (a terminal moraine, which dams a lake where the floor behind it is lower) and along the valley sides (lateral moraines), a few blocks high and broken by gaps.
  - Drumlins: swarms of smooth egg-shaped hills, a few hundred blocks long and 3 to 7 blocks high, on fairly level ground that lay under thick ice, all lying along the way the ice flowed, the blunt end towards where it came from.
  - Eskers: long, narrow, winding ridges (about 20 to 30 blocks wide, 3 to 6 high, up to 2 km long) left by rivers that ran under the ice, running the way it flowed and ending where it ended, their crests rising and falling. Streams cut gaps through eskers and drumlins.
- `/realisticrivers goto cirque|hanging|moraine|drumlin|esker [radiusKm]` takes you to the nearest of each. The `/realisticrivers` spot report says how thick the ice-age ice was where you stand and which of these you are on.
- Cirques, hanging valleys and moraines are only made where no neighbouring 16 km tile of the land blends in (all but a band about 1 km wide either side of each tile edge), so each is whole, as lakes are.
- Worlds whose river settings were locked before 0.9.35 keep their land (`GlacialLandforms`, settings version 46); the change shows only in a new world. The land cache gets a new letter ("m").

## 0.9.34
- Pools in river bends. A river's bed is now scoured deeper on the outside of its bends, as in real meandering rivers, by Thorne's (1997) rule for the deepest point of a bend against the river's mean depth: up to about 1.9 times the straight-reach depth in the tightest bends, about 1.3 times at a bend radius of ten channel widths, none on straight reaches. Only the bed is cut deeper; the water stays at its level, so a river keeps its even steps and gains deep spots at the bends. A river of 100 km², 1 block deep on straight reaches, is 2 blocks deep in its tight bends; one of 1,000 km², 3 blocks deep, up to 5. Worlds whose river settings were locked before 0.9.34 keep their even beds (`BendPools`, settings version 45; 44 is the volcanoes').
- The world map (`/realisticrivers worldmap`) no longer reads chunk columns that are still being generated (waiting for their neighbours): their height map is already there but the world does not serve their blocks yet, so their water and snow read as missing. That made whole lakes look cut off in walls along the edge of the generated area, and patches of snow-free ground. They are now left blank and counted in the report.
- `/realisticrivers worldmap 0 explored` (or `WorldMapRadius` 0 in the automatic test) maps every area of the world generated so far: the map regions the save holds, found by spreading out from the spawn and the online players (areas up to about 1 km apart are found from one another).
- The world map on the mod's own land compares the world's lakes with the land simulation's every 16 blocks and reports where they disagree (lakes missing from the world, still water the land has no lake for, and ground far off the land's); the CSV gains the land's ground and lake top.
- The world map names the world's real seed, reads water down from where the rain stops (so water over a height map that lags behind is still found), follows sea water down to the map's floor, and reads in smaller batches, so the server pauses less while it runs.

## 0.9.33
- Volcanoes on the mod's own land, in new worlds whose sea comes from the plates. They stand where the plates feed them, so they line up with the land the plates already raise:
  - Island arcs (two ocean plates meeting): chains of steep stratovolcanoes that make up the islands, with a few calderas and cinder cone fields.
  - Continental arcs (an ocean plate sinking under a continent): a line of large cones 5 to 10 km inland of the coastal range, with calderas and cinder cone fields.
  - Hotspots: broad shield volcanoes over plumes in the ocean, which build or widen islands, and now and then a huge caldera over a plume under a continent.
  - Rifts (a continent pulled apart): fields of small cinder cones, a few small shields and stratovolcanoes.
- Their shapes are laid on the land at block scale, as the waves' coasts are:
  - Stratovolcanoes are 2 to 4.5 km across, rising up to 105 to 180 blocks above the land around (in a world 384 high), their flanks steepening towards a summit crater.
  - Shield volcanoes are gentle domes 4 to 12 km across, often with a steep-walled pit crater on top.
  - Calderas are a ring of cliffs 1.4 to 7 km across around a level floor below the land around; most hold a crater lake, filled part way up to the lowest point of the rim.
  - Cinder cone fields hold 4 to 10 cones 140 to 340 blocks across, each about half as high as it is wide with a crater on top; young cones are covered in loose cinder (gravel of basalt).
  - Each volcano is young (smooth, its crater whole), worn (gullies down its sides, a little lower) or old (much lower, cut by deep gullies, its crater gone, and on some old stratovolcanoes only the steep rocky core left standing).
  - A volcano is built of andesite (arcs, calderas) or basalt (shields, hotspots, rifts, cinder cones): the game's rock strata under it are turned to that rock from its surface down to a few blocks below where the land around lies, before the soil is laid.
- Volcanoes keep room under the top of the world: on high land they stand lower, and where less than half would fit they are left out. They keep off big streams (which they would dam) and lakes, and cinder cones off small streams and out of the sea. Rivers are planned around and off them, and crater lakes are planned as lakes above sea level.
- Offline on three seeds over 200 by 200 km (landcover 60%): 60 to 90 volcanoes, about 4% of the land within 3 km of one, none deep inside continents away from rifts and plumes. Each column costs well under a microsecond more to build.
- `/realisticrivers goto volcano|caldera|cinder [radiusKm]` takes you to the nearest volcano of the kind, and says what it is, how old, what fed it and how high it stands.
- The game's geologic activity world setting scales how many, around its default: "Rare" gives the amount below, "Uncommon" about 1.4 times as many, "Common" 2 times, "Very common" 2.8 times, and "None" none (the square root of the setting over Rare's).
- The game's hot springs, and the lava and hot water trickling in its caves, gather at volcanoes. The game puts them only where a hidden geologic activity value on its climate map is high, which it sets at random (more often high with a higher setting). The mod now raises that value on volcanoes and a little past their foot: highest on young ones, less on worn ones, about half on old ones (where hot springs are few). Elsewhere it stays the game's own, so hot springs stay as rare away from volcanoes as the setting makes them; temperature and rain are untouched.
- New config setting `VolcanoAmount` (default 1; 0 for none, up to 3), locked into each new world. Worlds whose river settings were locked before 0.9.33 have no volcanoes (`Volcanoes`, settings version 44). Built land in the land cache is unchanged (volcanoes are laid on it as chunks are made), so no new cache letter.
- Includes 0.9.32 (the Farseer fix, PR 34).

## 0.9.32
- Farseer 1.4.0 starts on game 1.23. Farseer was made for 1.22 and, on 1.23, never creates the table its far-terrain database needs, so it stopped at start with "no such table: region" (the game changed the method Farseer used to create it). When Farseer is installed and needs it, this mod now creates the table for Farseer, using Farseer's own code, just before Farseer opens its database. The fix turns itself off once Farseer is updated for the new game method (or on 1.22, where Farseer's own code runs), and does nothing without Farseer. With 0.9.31's terrain sampler hook, Farseer's horizon then shows the mod's own land.

## 0.9.31
- Far terrain drawn from Algernon's Terrain Sampler now shows this world's land. The sampler (a library other mods use to read terrain they have not generated) predicts heights from the game's own terrain formula, so in worlds on the mod's own land, mods such as Farseer drew hills, valleys and seas on the horizon that were not there. When the sampler is installed and the world uses the mod's own land, its column height (`GetBlockColumnHeight`, also behind its `/terrainsampler columnheight` command) now returns the height of the own land's surface, or a lake's water level where a lake above sea level covers the column. Worlds on the game's terrain are left alone, and nothing changes without the sampler. The sampler's detailed `SampleColumn` still reads the game's formula (Farseer does not use it). Far land not yet built is built (and cached) when it is first sampled, on the sampler's callers' threads.

## 0.9.30
- New worlds on the mod's own land no longer start up a mountain. The game always puts a new world's spawn at the middle of the map at whatever height the land has there, and it makes a place about 1 °C colder for every 6 blocks above sea level. On the mod's land the middle of the map is often a coastal range, so a spawn meant to be temperate landed 80 to 150 blocks up at -7 to -15 °C. Now, on a new world's first start, the spawn moves to the nearest low, level, dry ground within 4 km of the middle (3 or more blocks above sea, away from streams, lakes and the sea) whose temperature is closest to the one the game meant at sea level there, so the starting climate setting holds again. The server log says where it moved and why. Offline on four seeds: spawns 102, 156, 21 and 25 blocks above sea moved 0.6 to 1.6 km to ground 3 to 10 blocks above sea, within 2 °C of the meant temperature. The spawn chunks at the map's middle are still made (the game loads them before any mod can say otherwise), so the first start takes a few seconds longer when the spawn moves.
- Deeper water in new worlds:
  - Rivers are cut as deep as their full (bankfull) channel, about twice the mean depth at the mean flow they used before, so a river of 100 km² is 1 to 2 blocks deep in the middle and one of 1,000 km² 3 blocks, instead of 1 block almost everywhere.
  - With the sea from the plates, the sea floor now falls away quickly from the shore to a shelf about 20 blocks deep instead of staying a few blocks deep for a kilometre or more. Offline on two seeds: median depth 3 to 4 blocks within 128 blocks of the shore became 7 to 10, within 512 blocks 6 to 7 became 18 to 20. The coasts, the land, beaches and barriers stay where they were (they are placed from the old shelf).
  - Lakes above sea level are dug 1.5 times deeper for about the same shore.
- Worlds whose river settings were locked before 0.9.30 keep their water and spawn (`DeepWater` and `LowSpawn`, settings version 43). The land cache gets a new letter ("e") for the deeper lakes.

## 0.9.29
- `/realisticrivers worldmap [radiusBlocks] [generate]` maps the land a world really has around you, as it is saved, without generating anything (unless `generate` is added): a relief map coloured by height above sea with water coloured by its depth (sea, lakes and other still water, the mod's river water and ice told apart) and snow whitened, a temperature map with the freezing line, a text report (heights and height bands, water share and depth bands of each kind with the deepest spots, temperature by height, the player's and the world spawn's ground, water and temperature) and a CSV every 16 blocks, in `VintagestoryData/RealisticRivers/worldmap/`, also copied as `worldmap_latest.*`. Default radius 1024 blocks (one pixel a block), up to 4096 (sampled every two to four blocks). Chunks it loads are read in small batches and unloaded again. The automatic test has a matching `worldmap` target (`WorldMapRadius`, default 1024).

## 0.9.28
- The mod's own land builds much faster in new worlds. Each wide window (the ~98 km simulation that grows ranges and valleys) now runs a sixth of the steps, each six times longer (`WidePace` 6), and each 16 km tile a sixth instead of a third (`LandPace` 6). The ranges, valleys and rivers stay where they were and the land stays within a few blocks of the step-by-step result (offline previews over 60 km on three seeds: 1.5 to 2.5 blocks apart on average; the middle of the land and the peaks a block or two higher, as the larger valleys are a little shallower when the run stops; single valleys can differ more locally). Offline a window builds in about 1.8 s instead of 7.6 s and a tile in about 1.3 s instead of 2.7 s; on a test server (i9-12900K) a new own-terrain world generated spawn and the square kilometre around it in about 33 s instead of 40 s, as fast as the game's own terrain. Worlds whose river settings were locked before 0.9.28 keep their land (`WidePace` 1, settings version 42, and the `LandPace` stored with them); the land cache gets a new letter for the faster windows.
- Faster in every world, with exactly the same land (checked bit for bit offline): water routing in the land simulation takes fewer steps per cell and skips open sea far from the coast, and the per-cell steps that do not depend on each other (flow path picks, hillslope creep, uplift, reading each corner's start and the sea map) run side by side on several threads.
- The terrain test in a test data folder (with `realisticrivers-autotest.json` enabled) now times every world generation step, the game's and the mod's, and lists them in its report, during the test and since the world started.

## 0.9.27
- Lakes above sea level on the mod's own land. The land simulation's streams wore every hollow down to its outlet and its lakes silted up, so the land had no lakes at all above the sea (offline, over 32 by 32 km on two seeds: not one lake column). Now basins are dug into valleys behind a sill, deepest along the valley's lowest ground, so the water fills the valley to the sill's level and its shore follows the valley's own contours:
  - In valleys the ice-age glaciers filled, and for about a kilometre past where they ended, lakes are common and deep: long trough lakes and lakes held back by moraines, as in once-glaciated mountains.
  - Elsewhere lakes are fewer and shallower, gathered into lake districts by slow noise, with wide stretches of land between that have none.
  - A lake's surface is level right to its shores, and it freezes over in cold places by the game's rule for new water, at the lake's own height.
  - Offline on a world 384 high, lakes covered 2 to 9% of the land on three samples 16 km across, the largest about 5 km², up to about 110 blocks deep in high mountains and under 10 in glaciated lowland.
- Rivers are planned with these lakes. Before, the planner did not know of any lake above sea level, so a river through one cut its channel down the lake floor and on through the outlet, which would drain the lake, and lakes beside a river were banked off from it. Now a river reaches a lake at its surface, crosses it as the lake's own still water and leaves over the outlet at the lake's level, then falls away below it. Offline on one 16 km tile: river points below the surface of the lake they ran through, 6,615 before and 0 after. The river's bank is still built against a lake that stands above or below the river beside it.
- `/realisticrivers goto lake [radiusKm]` takes you to the shore of the nearest lake above sea level and says its surface height and depth.
- Lakes are only made where no neighbouring 16 km tile of the land blends in (all but a band about 1 km wide either side of each tile edge), so every lake is whole; those bands have none.
- Worlds whose river settings were locked before 0.9.27 keep their land and rivers (`RaisedLakes`, settings version 41); the change shows only in a new world. The land cache gets a new folder (letter "l").

## 0.9.26
- Coasts shaped by the waves on the mod's own land (with continents from the plates). Before, the coast was simply wherever the land met sea level: grass ran down into the water, with a scatter of one-block sand specks offshore. Now the shore is reshaped over a few dozen blocks either side of the water line, by how high the land behind it rises and how open the sea before it is (how far the sea runs from it in each direction before meeting land):
  - Low coasts facing the waves get smooth sandy beaches: small coves are filled and small points worn back, a berm stands one to three blocks above the water, the sea floor deepens away from it along an equilibrium beach profile, and coasts facing open ocean get a band of dunes behind the beach. Sheltered bays keep their grassy shores.
  - High ground facing the waves is cut back into sea cliffs, more where the waves are strong and in coves: a rock platform lies just under the water at their foot, sea stacks stand on it here and there, and some coves have a small shingle (gravel) beach.
  - Where a low coast has a wide shallow sea before it, the sand builds barrier islands a little offshore with a lagoon of calm shallow water behind them, broken by tidal inlets; the same outline runs across the mouths of bays from the headlands as bars and spits. About half of such coasts have them.
  - Rivers of more than about 12 km² end in estuaries: the last few hundred blocks of their valley are drowned by the sea, widening toward the coast into a funnel, with low marshy banks.
  - Lagoon, estuary and shoreface water is salt water. Beaches, dunes and barriers are covered with sand of the rock beneath, cove beaches with gravel, after the game lays its soil.
- `/realisticrivers goto beach|cliff|barrier|lagoon|estuary` finds the nearest of each. The terrain test report says whether a world has these coasts and how long their patches take to build.
- The river planner plans rivers on the land without the shores (they change the ground only near the water line); rivers are carved into them as the chunks are made.
- Worlds whose river settings were locked before 0.9.26 keep their coasts (`WaveCoasts`, settings version 40); the change shows only in a new world. The land cache is unchanged (shores are laid as the chunks are filled, not stored). Each 1 km stretch of coast takes about half a second more the first time chunks near it are made.

## 0.9.25
- Rivers lay down sediment on the mod's own land. Before, rivers only ever wore the land down, and only lakes silted up, so every valley ended in the same V and the plains beyond the mountains were just lower hills. Now, where a stream leaves ground that rises fast for ground that barely rises (a range front, a basin between ranges, a plain beyond the uplands), it drops the load it can no longer carry: its bed builds up until it is steep enough again, and the fill spreads sideways over the lower ground beside it, falling away at the stream's own gradient. That makes alluvial fans and aprons below the mountains, and valley floors and basins filled flat with alluvium. Inside the ranges nothing changes. Fills are at most about 10 simulated blocks thick, thinner high up (where the taller land would raise them more); offline on a world 384 high, a lowland valley at a range front filled from 6-15 to a flat floor about 24 blocks above sea. Ground on sediment keeps little of the hills' fine detail, and valley floors on it are up to twice as wide.
- River terraces: along some stretches of the valleys (about half, in reaches several kilometres long), rivers of 2 km² and more have cut back down into their own fill, as the ice ages made most lowland rivers do, so the floor lies a few blocks lower and steps of flat ground (about 2 simulated blocks high each) line the valley sides up to the old floor.
- The `/realisticrivers` spot report on own land with sediment says how much sediment lies there.
- Worlds whose river settings were locked before 0.9.25 keep their land (`Sediment`, settings version 39); the change shows only in a new world. The land cache gets a new letter, so no old land is reused. Building a wide window takes a few percent longer.

## 0.9.24
- Taller land on the mod's own terrain. The land simulation settles where rising and wearing balance, which is only a few dozen blocks above sea level, and its heights were fitted to the world almost as they were: on a world 384 high, half the land lay within about 30 blocks of the sea and even the highest summits only about 100 above it, so every place looked flat however far you went, and `goto mountain` found low hills. Now higher ground is stretched before it is fitted: coasts and valley floors keep about their height, ground 25 simulated blocks up is doubled and higher ground rises more, so hills stand two to three times higher and ranges reach well up the world (offline over 80 km of land on a world 384 high: the middle of the land 31 to 60 blocks above sea, the highest 1% 64 to 174). Valleys cut into high ground are deeper in the same way. Glaciers follow the real height: since the land stands taller and colder, their snow line sits lower on it, so cold ranges carry more ice. Worlds whose river settings were locked before 0.9.24 keep the lower land (`TallLand`); the change shows only in a new world.

## 0.9.23
- Fjords and glacial valleys on the mod's own land. The land had no glaciers, so cold mountains looked like any others and fjords could not form. Now the land is shaped by the last ice age: the game's climate at each place, made 7 °C colder, sets a snow line, and above it ice builds up and flows down the valleys until it melts below the line. Glaciers cut their valleys faster than rivers and spread across them, wearing the sides into broad U-shaped troughs with flat floors and steep walls. Where they reach the sea they cut below sea level, and the sea floods those troughs as fjords: narrow, branching arms of salt water reaching kilometres inland between walls, about 8-15 blocks deep. Like real fjords (Norway, British Columbia, Chile) they need cold coasts with mountains, so they are common towards the poles, rare in temperate land and absent in warm climates, where only the highest ranges carry glaciers. Glaciated ranges stand lower than before (the ice wears them down). Rivers end at a fjord as at the sea. Worlds whose river settings were locked before 0.9.23 have no glaciers (`Fjords`).
- `/realisticrivers goto fjord [radiusKm]` takes you to the water's edge of the nearest fjord (the drowned glacial valley itself, not just any narrow arm of the open sea): at most about 1.3 km across, with land on both sides rising at least 15 blocks within about 400 blocks. It says which way the water lies and how deep it is. If there is none, it gives the sea-level temperature there, since fjords need a cold coast.
- The `/realisticrivers` spot report on own land with glaciers gives the ice-age snow line there and says when you stand in a fjord.
- Land with glaciers takes longer to build in cold places: about half as long again for the wide layer and a fifth for tiles in offline tests. Warm places skip the ice entirely.

## 0.9.22
- Rock hardness on the mod's own land comes from the plates. It was plain noise that knew nothing of the plates, so valleys and ridges ignored the geology. Now the cores of ranges where plates push together are hard crystalline rock, so the highest ground stands on them; their flanks are folded belts of hard and soft bands running along the range, so valleys follow the soft bands and ridges the hard ones; rifts fill with soft sediment and wear into low basins; coastal plains are soft young sediment; deep inside continents old shield rock is bare in places and covered by somewhat softer flat-lying rock elsewhere; islands on oceanic crust are hard volcanic rock; and scattered granite plutons a few kilometres across stand out as hard knobs. On average the rock wears as fast as before, so the land keeps about its height; the highest peaks stand somewhat higher. The rock blocks the game places are unchanged. Worlds whose river settings were locked before 0.9.22 keep the noise (`PlateRock`).
- The `/realisticrivers` spot report on own land names the bedrock the land was shaped on and how hard it is.
- `/realisticrivers coast` took you to high ground far from any sea on worlds whose sea comes from the plates: the shallowest values of the ocean map (a slight dip of the plates' crust) can lie under land the simulation raised well above sea level, and the search stopped at the first one. Now a place counts as sea only where the ground there is below sea level.
- New command `/realisticrivers goto mountain|plateau|valley [radiusKm]`: teleports you to the nearest mountain summit (the top of its area, well above sea level and at least 40 blocks above the land within about 500 blocks), plateau (high ground flat to within 6 blocks over about 400 blocks, with land at least 25 blocks lower nearby) or valley floor (the lowest point across a valley whose sides rise at least 30 blocks within about 400 blocks), searching out to 4 km by default. Fjords are not made by the land yet.

## 0.9.21
- Continents and coasts from the plates on the mod's own land. The sea came from the game's ocean map, which knows nothing of the plates, so mountain ranges ran out to sea anywhere and coasts ignored them. Now each plate is continental or oceanic crust, neighbouring continental plates group into continents, and the coast runs near the boundaries between the two kinds, bent into bays, headlands and peninsulas, with a shallow shelf before the deep ocean. Where an oceanic plate pushes into a continent the range it raises stands right on the coast; chains of islands rise where two oceanic plates push together, narrow seas open where a continent is pulled hard apart, and a few lone hotspot islands stand in the ocean. The game's landcover setting still sets how much of the world is land (most of it by default) and its ocean scale how large oceans and continents are, and spawn and story locations are always on land. The game's own ocean map is replaced with this one, so everything that reads it agrees. Worlds whose river settings were locked before 0.9.21 keep the game's ocean map (`PlateCoasts`).
- On these worlds land deep inside a continent rises slower, falling to 30% of the plates' rate from about 3 to 18 km inland: far from any sea the simulation cannot wear land down, and it rose to the top of the world as a flat, frozen plateau. Ranges inside continents still stand above the plains around them.
- New commands `/realisticrivers coast` and `/realisticrivers mouth`: teleport to dry land at the coast nearest to spawn, or to the bank of the river whose mouth into the sea is nearest to spawn. On worlds with large continents spawn can lie tens of kilometres from the sea.
- The plates' uplift is unchanged for older worlds, so older own-terrain worlds keep their land exactly.

## 0.9.20
- Rivers flow through the ponds and lakes on low ground instead of skimming their edges. The planner saw the land only at the centre of each 64-block cell, so most ponds were invisible to it, and lowland meanders swung up to about 70 blocks sideways without looking at the ground: on flat land dotted with sea-level ponds, rivers kept clipping water edges. Now cells whose centre is low are searched on a 16-block grid; where a quarter or more of a cell is under water it counts as water, and a river through it passes the middle of that water, so it runs into the pond or lake and leaves at its outlet. Meanders ease out near water. Planning searches more ground on lowland, so tiles there take somewhat longer to plan. Worlds whose river settings were locked before 0.9.20 keep their courses (`FlowThroughLakes`).

## 0.9.19
- Rivers open into the ponds and lakes they run through or beside. Where a river's channel crossed or grazed standing water, a three-block bank was built up out of the water's floor on each side of it, and ponds too far to fill whole had their part on the river's bank filled into a shore, so the river ran past the water between thin strips of land, like the sea jetties 0.9.12 removed. 0.9.18 only stopped this on the first stretch of a river into a lake. Now the channel is cut through the water as before and the pond or lake stays around it. Small ponds that crowd a river are still filled whole, and ponds above sea level still get a shore along the river so their water does not stand above the cut bank. Worlds whose river settings were locked before 0.9.19 keep the strips (`OpenIntoWater`).

## 0.9.18
- Rivers open into lakes. Where a river runs on across a lake's shallows to the real shore (the planned shore can be tens of blocks off), its banks were built up out of the lake floor as two thin strips of land, like the sea jetties 0.9.12 removed, so the river ran into the lake between them. Now only the channel is kept there, with its flowing water, and the lake stays around it. Worlds whose river settings were locked before 0.9.18 keep the strips (`OpenLakeMouths`).

## 0.9.17
- Code tidying, no change to generation. Everything the river carver decides about one block column (the sea where a mouth opens, filling small ponds, banking own-land lakes, keeping or cutting ponds on the river's course, the channel and its banks, the kind of water, ice, where the bed is dressed and boulders and waterfalls go, and which columns are put back after the soil pass) is one column outcome (`ColumnOutcome`, see GLOSSARY.md), which names no blocks. The carver reads each column, asks for its outcome and writes it into the chunk. `ColumnCarve` is folded into it.
- Unit tests cover the column outcome, including every channel column below sea level of a planned tile holding water and nothing being laid over salt water. A side-by-side run of the old and new carver on about 7 million generated columns, across random world settings, gave identical blocks, height maps and refill records.

## 0.9.16
- Code tidying, no change to generation. Rivers are planned on the world's ground (see GLOSSARY.md): one interface (`IGround`, height, salt water and rain at a column) with two adapters, the prediction of the game's terrain (`VanillaGround`) and the mod's own land (`OwnLandGround`). The planner chooses it when it locks the world's settings, and the own-terrain filler builds from the same land, instead of the filler patching its land into the vanilla prediction at start-up. Only the game's terrain offers its rock, so only it is eroded, as before.
- The `/realisticrivers` spot report, the river test run's terrain check and the other-terrain-mod check compare against the world's ground (as they already did on own land); the spot report says "predicted ground" instead of "predicted vanilla surface".
- Unit tests compile the river planner too and plan whole tiles on hand-made ground. New GLOSSARY.md names the mod's terms.

## 0.9.15
- Code tidying, no change to generation or to what test reports measure. The river test run's measuring and report code is its own class (`RiverTestAnalysis`), apart from the code that picks the place and loads the land. Planned river points are collected and copied as whole values (`RiverPoint`) while a tile is planned and stitched, instead of field by field across ten parallel lists; tiles still keep each field in its own array.
- Unit tests (`tests/RealisticRivers.Tests`, see README) cover the code that needs no game.

## 0.9.14
- Valleys on the mod's own land get floors and side slopes. The streams the land drains along are traced as smoothed lines, and ground near each line is lowered toward the stream by its distance from the line: a floor that widens with the stream's size and is wider on gentle reaches (several channel widths for a large lowland river, almost none on a steep mountain stream), then valley sides that rise to meet the hillsides. Ground is only lowered, never raised, and leaves no closed hollows.
- Valleys and ridges no longer run dead straight along the land's 64-block grid for kilometres: the land is read at gently shifted positions (up to about 140 blocks), which bends them into curves. Rivers are planned on the same land.
- Block-scale roughness stays off valley floors and grows with height above them, with a little ridge detail on high ground.
- New config setting `OwnLandPondFixes` (on), for testing: off leaves the game's ponds and lakes beside rivers as the game makes them on new own-terrain worlds.
- Own-terrain worlds whose river settings were locked before 0.9.14 keep their land.

## 0.9.13
- River test report: the sea where a river opens into it no longer counts as a pond left open to the river. Generation unchanged from 0.9.12.

## 0.9.12
- River mouths open straight into the sea. Where a river's planned course ran on over salt water, its banks were built up out of the sea floor as two thin strips of land, like jetties, with the river running on between them; now nothing of the river (water, bed or banks) is laid in the sea, so the river meets the sea where the land ends. Worlds whose river settings were locked before 0.9.12 keep the strips.

## 0.9.11
- River test report: each dry spot in a planned channel names the block at the ground and the block above it, to find what fills those columns. Generation unchanged.

## 0.9.10
- Wavy coasts on the mod's own land: the game's ocean map is read at positions shifted by smooth noise (up to about 100 blocks), so shores wander in small bays and headlands instead of tracing the map's long, smooth outlines as straight lines (the own land is nearly level beside the sea, so those outlines showed). Rivers are planned on the same coasts. Own-terrain worlds made with 0.9.9 or earlier keep their coasts.

## 0.9.9
- Coasts on the mod's own land come from the game's ocean map alone: no more bays with shallow and deep parts split by straight edges, or wide shallow arms of the sea with straight sides. Land the fine sea map calls land is no longer left below sea level by the coarser one. Own-terrain worlds made with 0.9.8 or earlier keep their coasts.
- Land building runs at lower thread priority, so the server and a game client on the same computer keep up while it works ("host not responding").
- The land around spawn starts building while the server starts.

## 0.9.8
- Much faster land on the mod's own terrain. Each 16 km tile now takes about 3 s to simulate instead of 13 to 18 s, and each 98 km area about 5 s instead of 8 to 14 s; a full test world generates in about 40% of the time 0.9.7 needed. The drainage routing at the heart of the simulation uses a radix heap (same result, a fraction of the cost) and no longer throws away memory every step; new worlds simulate tiles in 3 times fewer, longer steps, which gives the same land to within a few blocks.
- Everything a river plan needs is built side by side on several threads instead of one piece after another.
- Built land is kept on disk for each world (data folder, RealisticRivers/Land, about 30 MB per explored world; safe to delete), so reopening a world or coming back to an area does not simulate it again.
- Terrain test report: generation time, land build and cache counts, and river planner time.
- Worlds whose river settings were locked before 0.9.8 keep their land exactly as before (built faster, the same blocks).

## 0.9.7
- Ponds too far from a river to be filled whole, and lakes above the sea (which no river runs into), now have the part lying on a river's bank (up to 24 blocks from the channel, wandering further out) filled into a shore, so their still water no longer stands on the bank; the rest of the pond stays. 0.9.6's lake banking only reached lakes of the terrain step, which were not where the bank water came from.
- Worlds whose river settings were locked before 0.9.7 keep that water.

## 0.9.6
- No more combs of identical streams on long, even hillsides. Hill streams started on every planning cell of a steep slope, so a long mountainside got a row of parallel streams one cell (64 blocks) apart, all bending alike. A hill stream now starts only in a hollow, where water from the slopes on both sides gathers: its drainage must be at least twice that of a one-cell-wide strip running its whole length. Branching valleys keep their streams; even slopes stay dry until their water meets in a valley.
- Lakes of the mod's own land that reach a river's bank are filled with ground up to their surface along the bank, so their still water no longer stands on the bank beside the flowing river; the rest of the lake stays behind that bank.
- Worlds whose river settings were locked before 0.9.6 keep the earlier stream heads and lake edges.

## 0.9.5
- Rivers on the mod's own land. The river planner now reads the simulated land's heights (with the game's ocean and rain as before) instead of predicting the game's terrain, so rivers are planned along the simulated valleys and cut into new own-terrain worlds. The planner's own erosion pass is skipped there, since the land is already worn by the simulation. Own-terrain worlds made with 0.9.0 to 0.9.4 keep their rivers off.

## 0.9.4
- More hills on the mod's own land between the mountain ranges: each plate's own slow rise is higher (0.9.3 left most places within 20-40 blocks of sea level).

## 0.9.3
- Fixes 0.9.2, where the mod's own land came out almost entirely under water: the simulation let rivers and slopes near the coast wear the land down to the sea floor instead of the sea's surface, so whole areas sank below sea level. Land beside the sea now wears down only to sea level.

## 0.9.2
- The mod's own land (`OwnTerrain`) is now grown by a landscape simulation instead of plain noise. The world is split into drifting plates; where two push together a range rises, where they pull apart the land sags. The land rises at those rates while rivers cut it down and slopes creep downhill until the two balance, so ranges have branching valleys, ridges and spurs, and every valley drains to the sea or a lake. Plates and ranges grow wider with the world's landform scale setting.
- Two layers: about 98 km areas at 384-block cells for ranges and big valleys, and 16 km tiles at 64-block cells for the finer valleys; areas and tiles overlap and blend, so the land is the same in whatever order chunks are made. The sea comes from the game's ocean map, so landcover and ocean scale still work. Small lakes the simulation leaves in hollows are filled with fresh water. Peaks are eased down to fit under the top of the world.
- The first chunks in a new area wait for the simulation: about 10 to 15 seconds for each 98 km area and each 16 km tile. Rivers are still not cut into this land; the valleys are dry except for lakes.
- Terrain test report: a line with how many areas and tiles were simulated and how long each took.

## 0.9.1
- Fixes 0.9.0, where the mod's own terrain never switched on and the river planner was off in every world: the own-terrain system started before the game had set up its region maps and landform data, found them missing, and gave up. It now starts after the game's world generation systems and the river planner.

## 0.9.0
- First step of the mod's own terrain. With the new config setting `OwnTerrain` (off by default, locked into each new world), the game's terrain step is swapped for the mod's: each chunk is filled with rock up to the mod's own ground height, sea water where the game's ocean map has ocean (so landcover and ocean scale still work), fresh water or lake ice in hollows below sea level, and the game's later steps (rock layers, soil, snow, caves, ores, plants, structures) run on it unchanged. The game's terrain code is not patched; its handler is replaced in the same place in the terrain pass.
- The land is a plain first draft: uplands and hills from seeded noise, sized by the world's landform scale, raised a little by geologic activity. It is there to prove the rest of world generation works on land the mod shapes; the landscape simulation replaces it in a later version. Rivers are not cut into it yet.
- Story locations stand on level ground: where the game forces a landform for one, the mod levels the ground there and eases it back into the land around it.
- New command `/realisticrivers terrain` and automatic test target `terrain`: generates the land around a position and reports which terrain made it, heights, land share, ground cover, rocks, caves and ores, with a map.

## 0.8.26
- The outlet river between a lake and the sea is cut again (0.8.25 left some uncut): a course's wet stretches are joined as before, and only those holding no long run under water are run through as marsh pools.
- Corner joins only link rivers whose ends lie within 192 blocks and whose second river starts no higher than the first; wider joins pulled river water below the ground in hills. Both under the 0.8.24/0.8.25 world settings, which no released world has.
- Near where a river meets a lake, ground that is under water when the river is cut is kept under the river's flowing water, because the soil pass can raise it into land afterwards in dry climates and leave the river stopping short.
- Test run: `/tp` heights come from the ground height.

## 0.8.25
- Small streams no longer vanish into strings of marsh pools on flat land near the water level. A course now counts as reaching a lake or the sea only where at least 6 planned points in a row (about 50 blocks) lie under water; shorter wet stretches are run through as a flowing stream. Locked into each world (`MarshFlow`); older worlds keep their channels.
- Test run: a new line counts planned points left uncut as lake or sea that are dry land in the world, with `/tp` spots.

## 0.8.24
- Rivers no longer end where two neighbouring tiles' plans meet at a tile corner. Near a tile's corners the plans of two neighbours meet on a diagonal; a river leaving one neighbour's plan across it is now joined to the other neighbour's matching river instead of stopping. Locked into each world (`JoinCorners`); older worlds keep their rivers.
- New command `/realisticrivers vanillawater on` turns the mod's river water into the game's own water (loaded chunks, chunks as they load, new rivers), so a world can be played on after removing the mod.
- Test run: the report gives `/tp` spots for channel water at the wrong level or missing, for still water touching flowing river water, and a new count of water standing on the banks beside a channel; the stray-water line now says those are ponds at least 24 blocks from the channel. New `corner` target (the widest river crossing a corner diagonal) and `vanillawater` automatic test target.

## 0.8.23
- Rivers reach the lake or sea they flow into. A river's course is planned from predicted ground, and on flat land near the water a prediction one or two blocks off moves the shore by tens of blocks, so a river could stop on dry land short of the lake. Where a course enters or leaves water, its first and last 12 planned points (about 100 blocks) are still cut, at the lake's level, wherever the real ground there is land.
- Locked into each world (`ReachShore`); older worlds keep their channels.
- Test run: a new line counts the places where a river enters or leaves a lake or the sea and how many stop short of the water, with a `/tp` command for the first. New `spot` target and `CentreX`/`CentreZ` automatic test settings centre a test map on any position.

## 0.8.22
- Small streams wander as far as real ones. Their wander was plain noise, which measured a sinuosity of only about 1.04 even after 0.8.20; it is now a swing of 3.5 to 7 blocks on a wave about 45 blocks long (varied by slow noise), which gives about 1.15, as measured on small real streams.
- Locked into each world (`StreamWander`); older worlds keep their courses.

## 0.8.21
- Test run: the `network` target's CSV adds the plain and rain-weighted drainage of the routing cell carrying each point (`cellAreaKm2`, `cellWetAreaKm2`), so length against basin area can be measured on both. No change to generation.

## 0.8.20
- Wide lowland meanders no longer fold into elbows where the river's course turns. A swing toward the inside of a bend now stops short of the bend's centre by two channel widths, easing in over a quarter wavelength either side, and any loop left is cut where the line crosses itself. In a test world a 29-block-wide river bent at 1.23 widths at such a corner.
- Small streams wander about twice as far as in 0.8.19, which measured a sinuosity of only about 1.03 against real streams' 1.1 to 1.2.
- Both locked into each world (`MeanderWithinBends`); older worlds keep their courses.

## 0.8.19
- Lowland rivers meander like real ones. Measured against real rivers (Danube, Rhine, Elbe and others), our big rivers were too straight: the most winding tenth of their length reached a sinuosity of 1.4 to 1.55, real lowland rivers 1.7 to 2.1. Where the valley falls less than 1 in 1000, bends now swing as far as Leopold and Wolman's meander amplitude, fading back to the narrow swing by 1 in 100. The two-width minimum bend radius stays.
- Streams under about 5 blocks wide wander on a short, irregular wavelength of their own (about 45 blocks), instead of running nearly straight.
- Both locked into each world (`SlopeMeanders`); older worlds keep their courses.
- Test run: new target `network` writes every planned river line of the tile, with the line each flows into, to `network_*.csv`, for measuring the whole network against real ones.

## 0.8.18
- A lake's outlet river is cut again. 0.8.17 left every short stretch of land between two stretches of water uncut, including the river that drains a lake into the sea or into another lake, so that river vanished. Now only land between two stretches of the same water (a spit or a weave along one shore) is left; land between two different lakes, or a lake and the sea, keeps its river.
- Test run map: land along a course left uncut at a shore is drawn as plain land, not as river bank.

## 0.8.17
- Rivers end at the shore. A river's planned course could run along a lake shore or a coast, so it went in and out of the water several times, and a course could leave the sea, cross a spit of land and go back in. Now, once a course reaches a lake or the sea, stretches of land shorter than about 320 blocks between two stretches of water are left standing, so the river enters the water once and leaves only where the water really drains on. Real stretches of river between two lakes are still cut.
- Nothing is laid into lakes or the sea along a river's course any more: before, the river's own water and a cut channel ran on across the sea floor, which showed on the map as faint rivers in the ocean.
- Locked into each world (`EndAtShore`); older worlds keep their courses.

## 0.8.16
- Rivers join lakes instead of crossing them on filled land. A river that reaches a pond or lake now runs into it and leaves from its outlet, and the water stays as it is around the river's course. Before, a river crossing a lake under 1 km² kept its channel and the lake was filled in around it, and the shore strip along bigger ones added more land, which on the map looked like thick brush strokes across the water. Small ponds that only touch a river from the side are still filled whole. Locked into each world (`RiversJoinLakes`); older worlds keep their crossings.

## 0.8.15
- Test run: reports what whole-pond filling did (ponds found, filled, too far, lakes, lake shore columns) and counts falling water at waterfalls as neither still nor flowing, so waterfalls no longer show up as still water touching the river. No change to generation.

## 0.8.14
- Fixes a game crash near waterfalls. The falling river water used the game's waterfall block class, whose splash particles expect four particle settings where the river water has one, so the client crashed a second after a waterfall came into view. Falling river water now uses the plain water class (no splash particles). Worlds made with 0.8.12 or 0.8.13 load safely with this version.
- Coastal ponds beside rivers are filled too. Vanilla floods low hollows near the coast with salt water, and the whole-pond fill only looked at fresh water, so those ponds stayed against the river banks. Salt-water ponds are now filled the same way, and the shore strip along big ones is filled too; the sea itself and lakes of 1 km² or more are kept.

## 0.8.13
- Rivers beside big ponds and lakes get a shore again. In 0.8.12 a pond too big to fill whole was left untouched, so lowland rivers ran straight against still water. Now a pond too big to fill (over about 1,600 columns) has only the strip along a flowing river filled, 10 to 22 blocks wide with a wandering edge, using the soil of the dry shore nearby, and the rest stays as a lake. Small ponds are still filled whole or not at all. Worlds with `WholePonds` only.

## 0.8.12
- Ponds beside rivers are filled whole or not at all, and only when they crowd the river: a pond is filled when any part of it lies within 6 blocks of a flowing river (before, every pond column within 38 to 90 blocks was filled, which could cut a pond in half far from the river). Ponds bigger than about 40 by 40 blocks stay as lakes.
- The fill matches the shore. Each filled column takes the top block and the block under it from the nearest dry shore columns around that pond, mixing where the shore changes: peat beside peat, sandy soil beside sandy soil, sand beside sand. Before, the pond's own wet gravel floor was used. Loose stones and plants standing in the pond go with the water, so no single water holes are left around them.
- Waterfalls: where a stream steps down two blocks or more, falling water hangs over the step from the upper water to the lower, so the water pours over the edge instead of stopping at a bare wall.
- Locked into each world (`WholePonds`); older worlds keep their earlier ponds and steps.

## 0.8.11
- Hill streams keep their water. A boulder dropped into a steep stream one block deep took the whole of its water, so steep hill streams were left with dry gaps. Boulders now need water at least two blocks deep (worlds with hill streams only).
- Test run: the river profile shows the bed, the water and the ground cut away above it (the water was hidden behind the old ground line); the planning grid line counts hill stream starts; the map's land shading runs to 160 blocks above sea level so plateaus show their relief.

## 0.8.10
- Streams now start in the hills. Rivers used to begin only where 0.5 km² of land drains to one spot, and vanilla's hills are scattered knobs that never gather that much before reaching the lowland, so every river began within 9 blocks of sea level and only ran past the hills. Now a stream also begins where the ground is steep enough for its drainage, following the channel-head rule real streams follow (drainage area times slope squared, Montgomery and Dietrich 1988): on a steep hillside from as little as 0.02 km². These hill streams are 1 to 2 blocks wide and run down into the rivers below. Locked into each world (`HillStreams`); older worlds keep their rivers.
- Test run: the `descent` target also finds streams under 2 blocks wide.

## 0.8.9
- Test run: reports the tile's planning grid by height above sea level (land, cells draining enough for a river, largest drainage, rain) and writes a map of the grid (`*_grid.png`), to find out why no river starts in the hills. No change to generation.

## 0.8.8
- Test run: new target `descent` goes to the river whose water drops most over about a kilometre of its course. Every test run now reports how high the tile's land and rivers reach (highest land, highest river water, highest river start, and the share of river points 10, 20, 40 and 80 blocks above sea level), and writes a side view of the target river from its start to its end (`*_profile.png`). No change to generation.

## 0.8.7
- Rivers flow straight through small lakes. Where a river crossed a lake under 1 km², it lost its banks and current for the crossing, and the pond fill beside the river stopped in a straight line wherever the crossing began, leaving straight-edged strips and wedges of land in the lake. Now the river keeps its channel and current through a small lake, and the lake is filled in beside it like any other pond, with the same soft edge. Large lakes and the sea are crossed as still water as before. Locked into each world (`SmallLakesFlow`); older worlds keep their crossings.

## 0.8.6
- Raised ponds beside rivers are filled in too. Vanilla drops small ponds into hollows after the land is shaped, many of them above sea level, and 0.8.5 only filled the sea-level ones. A new step at the start of the vegetation pass, when every pond reaching into a chunk is in place, fills still pond water (and pond ice) beside a flowing river with the pond floor's own soil, sand or gravel, grassed on top where it is soil. Plants then grow on it as usual.
- The filled band has a soft edge. Its width wanders between about 38 and 90 blocks from the channel, and the line between filled ponds and kept lakes wanders by up to 64 blocks, so the fill no longer leaves a straight 64-block arc or squares along the planning grid.
- Locked into each world (`FillRaisedPonds`); worlds started with 0.8.5 keep its fill.

## 0.8.5
- Small ponds beside rivers are filled in. Vanilla scatters many small sea-level hollows full of still water over lowlands, and a river cut through them ran through a field of pools. Now any pond within 64 blocks of a flowing river is filled with ground level with the river's water (vanilla then puts its usual soil on top), so the river runs through dry land. Lakes of 1 km² or more and the sea are kept, and rivers still flow into and out of them. Locked into each world (`FillPonds`); older worlds keep their ponds.

## 0.8.4
- No more twin rivers along tile edges. Where a tile keeps one of its own rivers near an edge because the neighbouring tile's plan has no match for it, that river now ends where it comes alongside one of the neighbour's rivers and joins it. Before, the two could run side by side in one valley for hundreds of blocks, sometimes flowing opposite ways.
- Delta branches fan out towards the open water seen from the split, instead of along the river's last heading, which could run along the shore. They cross small coastal ponds instead of stopping in the first one, and the split may lie beyond a pond. The biggest rivers, which often met a pond first, now get deltas again.
- Both locked into each world (`TrimAlongside`, `SeawardDeltas`); older worlds keep their earlier shapes.
- Test run: the stitching line reports how many own rivers were cut where they ran alongside a neighbour's.

## 0.8.3
- No more hairpin bends: river bends are eased to a radius of at least two channel widths, the tightest real meanders keep (Leopold and Wolman 1960). Big lowland rivers had a few bends of only 1.2 to 1.5 widths where meanders added to a curve in the valley.
- Deltas build where a river first reaches a large lake or the sea (at least 512 blocks of water along its course), with the split on dry land before it. Before, a river that crossed a lake on its way to the sea put the split of its sea delta inside that lake, so the branches were stubs a few blocks long. Past the lake the river keeps its full size; like real rivers that drop their sediment in a lake, it builds no second delta at the sea. Small ponds on the way don't count.
- Both locked into each world (`LimitBends`, `DeltasIntoFirstLake`); older worlds keep their earlier shapes.
- Delta scan: new outcome "no room" for a river whose split would land in water.

## 0.8.2
- Ponds beside a river no longer open straight into it. Where a pond touches a flowing river, the edge of the pond next to the channel is built up into a bank three blocks wide, level with the river's water, so still pond water and moving river water no longer meet. Rivers still flow into and out of the larger lakes on their course, where the lake water stays still as before. Locked into each world (`PondBanks`); worlds started with an earlier version keep their ponds open.
- The `delta` test run target now goes to the delta of the largest river within its search area instead of the nearest one.
- Test run: reports how many edges of still water touch flowing river water, and how many of those are ponds rather than lakes on the river's course.

## 0.8.1
- Deltas now form on rivers from 25 km² of drainage (about 13 blocks wide at the mouth) instead of 100 km². A scan of 125 tiles on five seeds found only one river mouth over 100 km², because a world with much ocean splits the land into many short coastal basins, so deltas never appeared. Rivers from 250 km² get four distributaries instead of two. Locked into each world: worlds started with an earlier version keep the 100 km² limit.
- New command `/realisticrivers deltas [radiusTiles]`: plans the 16 km tiles around you (no chunks generated) and saves a report and a map of every river mouth there, with its drainage area, how high the coast is where a delta would split, and whether it got a delta or why not.
- The `delta` test run target now searches outward ring by ring (`DeltaSearchTiles` in the automatic test config) until it finds a delta, instead of only the nine tiles around the start. New target `deltascan` writes the mouth report without generating chunks.

## 0.8.0
- Rivers meet across the edges of the 16 km planning tiles. Every other tile, like the dark squares of a chessboard, now takes its neighbours' rivers for 1.5 km along each edge, and eases its own rivers onto them where they meet, so both sides of an edge carve the same river at the same place and water level. Before, about one river in five jumped sideways or ended at a tile edge. Planning such a tile first plans its four neighbours, so the first tile of a new world can take a little longer.
- Locked into each world (`StitchTiles`); worlds started with an earlier version keep their earlier edges.
- Test run: reports how many rivers were joined at the tile's edges and how far they moved. The `large` target also finds lowland rivers whose water stands at sea level.

## 0.7.5
- Test run targets: besides the nearest river and deltas, a test run can now look at the steepest river, the biggest drop in water level, the widest river, or the river crossing a tile edge that the neighbouring tile continues worst (`/realisticrivers testrun [radius] [minWidth] [target]`; the automatic test takes several targets separated by commas).
- The test run map shows the planned centre lines (white dots) and the ends of each planned river line (yellow squares) over what was built.

## 0.7.4
- Fixed the sharp elbow in rivers that were moved onto lower ground. Moving a curve sideways toward the inside of a bend tightens that bend, and a large enough move folded it into a corner. Such moves are now scaled down so a bend keeps a radius of at least two channel widths.
- Test run: also writes the planned river points around the test area to a .csv file (position, width, water level, ground and how far each point was moved).

## 0.7.3
- The bend where a river mouth traced to the sea leaves the river is now a smooth curve about 240 blocks long, so the water no longer turns a tight corner a few hundred blocks inland. 0.7.2 only rounded the last few blocks of it.
- Where a river runs through a pond, the pond floor is cut to the river's channel and gets the river's sand or gravel bed, instead of keeping a bare rock floor with ridges where the pond was shallower than the river.
- Test run: reports the sharpest bend of the planned rivers, as its radius in channel widths.

## 0.7.2
- Rounded the bend where a river mouth traced to the sea leaves the river; it made a sharp kink a few hundred blocks inland.

## 0.7.1
- A river moved onto lower ground now bends into and out of the move over about 100 blocks, instead of jogging sideways over 30.

## 0.7.0
- River water is the mod's own water block. It is water in every way (buckets, drinking, plants, water wheels, mixing with vanilla water), but it flows in 24 directions, 15 degrees apart, instead of vanilla's eight, so the current and the moving surface follow a bend smoothly. Every direction pushes and moves as fast as vanilla's water along a compass point.
- Debug tint: `/realisticrivers tint on|off` gives river water a light magenta tint (30 %) in loaded chunks and newly generated ones, saved with the world, so rivers are easy to spot while the water still shows its flow. Replaces the opaque marker blocks (`markers`, `DebugMarkRivers`); new config `DebugTintRivers` starts new worlds with the tint on.
- Channels follow the low ground: where a planned river would cut a deep trench into a hillside, it moves up to 32 blocks sideways onto the lower ground beside it, easing in and out of the move. Junctions and deltas move with their rivers.
- River mouths reach water that stays: shallow coastal water that vanilla fills in dry climates now counts as land when a mouth is traced to the sea, so rivers no longer stop a few blocks short of it.
- Both are locked into each world (`FollowLand`); worlds started with an earlier version keep their earlier courses.
- Test run: reports how many flowing columns match the planned direction to the nearest 15 degrees.

## 0.6.4
- River mouths reach the open sea. The planner sees the land on a 64-block grid, where small lakes along a coast blur into the sea, so a river could end in a coastal lake short of the sea. Each river mouth is now traced block by block on the predicted ground, across the last strip of land to open water. Part of the lakes-drain setting, so worlds started before 0.6.2 are unchanged.

## 0.6.3
- Test marker block (`markers on`) is now bright magenta, so marked rivers stand out on the colour-accurate world map too. Its texture is written by `tools/gen_marker_texture.py`.

## 0.6.2
- Lakes fill and spill: a river flowing into a lake now leaves it again at its lowest shore and carries on to the sea, instead of ending in the lake. Only the sea (or an inland sea of 100 km² or more) ends a river. Locked into each world; worlds started with an earlier version keep rivers ending in lakes.
- The current no longer turns in 45 degree bands at bends. Vanilla water only flows in eight directions, so where a river points between two of them its water is an even, fine mix of both, weighted by its true direction, and the direction now turns smoothly along the river instead of jumping at each planned point.
- Stretches of river through small ponds flow like the rest of the river instead of being still water; only lakes the river crosses stay still.

## 0.6.1
- Test run: counts the current in rivers at sea level too (most lowland rivers), and reports still water columns; the delta target now searches the eight tiles around spawn as well.

## 0.6.0
- Fixed strips of land cutting across rivers. Where a river runs through a small pond or a lake below sea level, vanilla's soil pass raises that ground in dry climates and closed the river off. The river's channel is now put back under water after that pass, and channels that cross land the plan took for lake are carved like any other river.
- Rivers have a current. Their water is vanilla's flowing water pointing downstream, so it pushes swimmers and boats and sounds like a creek. Steep reaches (over 3% slope) use rapid water. Lakes and ponds the river passes through stay still. New setting `RiverCurrent` (on).
- Deltas: large, slow rivers (100 km² of drainage or more, on a low coast) split into distributaries a little way inland, which fan out to the sea or lake at about 35 degrees either side of the main channel (Coffey and Shaw 2017). The biggest rivers get four. New setting `RiverDeltas`, locked into each world; worlds started with an earlier version keep it off.
- Compatibility warnings: the server log and `/realisticrivers status` warn when a mod that replaces terrain generation or carves its own rivers is loaded (Rivers, RiverGen, Watersheds), and when the first chunks generated don't match the predicted terrain.
- New `/realisticrivers seams` checks how well rivers meet where planning tiles join. The test run reports this too, plus breaks along the rivers, how much of the water flows downstream, and rapids. The automatic test can aim at a delta (`Target: "delta"`).

## 0.5.0
- Erosion: before rivers are planned, each 16 km tile is worn down by rivers with the stream power model (Braun and Willett 2013). Hills get gullies and valleys, cut deeper in soft rock (shale, chalk, claystone, sandstone) than in hard rock (granite, chert, basalt). Land is never cut below sea level or deeper than 60 blocks.
- A new worldgen step lowers each new chunk column to the eroded height right after vanilla builds the land, so rock layers, caves, soil and plants all follow the new valleys. Tile edges are blended so the land has no seams.
- Rivers are planned and carved on the eroded land.
- New settings `ErosionStrength` and `ErosionMaxCutDepth`, locked into each world. Worlds started with an earlier version keep erosion off.
- `here`, `verify` and the test run compare with the eroded height; the test run reports how much land was lowered.

## 0.4.1
- River banks now meet the water at its own level, like a lake shore, then rise gently (half a block per block for the first few blocks) before the steeper valley sides. Animals and players can walk out of the river and drink from it instead of facing a one-block step.
- Where a river crosses a lake, the lake is left as it is instead of having a channel and banks cut across its shallows.
- The test run reports how high the ground beside the water stands.

## 0.4.0
- Every river now has a flow speed from its slope and depth (Manning's equation). `/realisticrivers here` shows it.
- River beds are loose material of the local rock: gravel where the water runs fast, sand where it runs slowly (Hjulström 1935).
- Steep reaches (over 3% slope) get scattered boulders standing in the water.
- Rivers freeze over in cold climates and at height, using vanilla's lake ice rule at the river's own level.
- The test run reports bed materials and frozen share.

## 0.3.4
- Fixed dry river reaches near sea level (often below a lake): vanilla's soil layer pass raises ground below sea level in dry climates and filled those channels with rock. Such channels are now restored right after that pass.

## 0.3.3
- Test run: finds river water hidden under overhanging trees, plants or snow, checks it is at the planned level, and splits stray water into possible leaks near rivers and vanilla ponds elsewhere.

## 0.3.2
- New `/realisticrivers testrun`: generates the land around a river and saves a map of what was really built, with the plan laid over it, plus a report (share of the planned channel holding water, stray water, terrain match away from rivers).
- Automatic test run for test servers, switched on by `ModConfig/realisticrivers-autotest.json`.

## 0.3.1
- Rivers no longer run in long straight lines across flat or filled ground: water there follows a smooth pattern from the world seed.
- Gentle meanders: every river swings sideways with a wavelength and amplitude set by its width (Leopold and Wolman 1960), varying along its length.
- New test command `/realisticrivers markers on|off` and config `DebugMarkRivers`: tops rivers with a dark marker block so they stand out on the world map.
- Worlds started with 0.3.0 get different river paths in chunks generated after updating.

## 0.3.0
- Rivers are now carved into newly generated chunks: channels sized from drainage area, still water whose level steps down towards the sea, tributaries that meet their main river at its level, and sloped banks.
- Rivers are planned in 16 km tiles (with 4 km of land around each tile) instead of one coarse whole-world map. Tiles are planned when needed and ahead of players.
- Small below-sea-level ponds no longer swallow the streams that reach them; rivers flow through them.
- River settings (`CarveRivers`, `RiverMinDrainageKm2`, `RiverWidthScale`) are locked into each world on first start.
- New commands `/realisticrivers find`; `map` now draws your tile's planned rivers and `here` shows the nearest river.
- Config version 2: `BasinMapMaxCells` removed; river and tile cache settings added.

## 0.2.0
- River planner, first step: predicts vanilla terrain height and surface rock for any column without generating it, and builds a whole-world drainage map in the background when a world starts (saved with the world). No blocks are changed yet.
- New admin commands: `/realisticrivers status`, `/realisticrivers map`, `/realisticrivers map detail`, `/realisticrivers here` and `/realisticrivers verify`.
- New config file `ModConfig/realisticrivers.json`.

## 0.1.0
- First version: empty mod that loads on Vintage Story 1.22.7 and 1.23.
