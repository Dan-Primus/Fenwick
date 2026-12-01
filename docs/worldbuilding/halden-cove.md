# Halden Cove — Town Bible (draft)

> **Model:** Halden Cove is modeled loosely on Arcata, CA. Its neighbor **Cairn's Reach** (one town over) is modeled on Trinidad, CA.
> **Tone:** *slightly timeless* — a general-store-and-brewpub world of fog, redwoods, and a working harbor. No visible phones or screens; the decade is deliberately unclear.
> **Status:** worldbuilding draft. Main characters and storyline come later. Background cast below = ~100 people.

---

## How this maps to the data model

Everything here fits the existing Fenwick schema with a few additions:

- **Every location is a `Character` row** with `CharacterType = Location` (mood/memory null). Its one-line description is the draft `LockedDescription` (the immutable identity anchor that also feeds image generation).
- **Every person is a `Character` row** with `CharacterType = Npc`. `Age` drives `CharacterRatingRules` automatically via the deterministic rule-deriver — **no hand-set rules**.
- **Minors are `ReferenceOnly`** (narrative-only: never live, rendered, or voiced), exactly like the existing seed character Alice. They are marked **[minor — reference-only]** below.
- **Demographics** (politics, education, household role, heritage) live in the `Personality` JSONB field — **not** new columns, so the schema stays stable.
- **Three relations** carry the world:
  - **Presence / schedule** — `ScheduleEntry(CharacterId, LocationId, TimeOfDay, Weight)`: who tends to be where, when. *(already exists)*
  - **Affiliation** — `(CharacterId, LocationId, Kind: Owner|Works|Lives|Regular)`: the durable person→place bond. *(proposed)*
  - **Relationship** — `(FromCharacterId, ToCharacterId, Kind: Spouse|Parent|Sibling|Friend|Rival|…)`: the person↔person edge. *(new — surfaced by this cast; the current model has no kinship/social edge)*

---

## The 25 locations

### Halden Cove (20)

**Square & civic**
1. **The Commons** — a worn green ringed by benches, a cast-iron bandstand, and a weatherbeaten statue nobody agrees about.
2. **Town Hall** — a stout brick hall with a four-faced clock tower that runs four minutes slow.
3. **The Public Library** — a small Carnegie-style stone library smelling of damp paper and woodsmoke.
4. **The Grange Hall** — a tall-windowed wooden hall for dances, meetings, and the harvest fair.

**Businesses**
5. **Driftwood Mercantile** — a cluttered, well-loved general store with creaking floorboards and a potbelly stove. *(the town anchor)*
6. **The Foggy Bean** — a steam-fogged coffeehouse where the town's gossip passes through.
7. **Harbor Light Books** — a narrow two-story bookshop with ladders, a sleeping cat, and shelves that lean.
8. **Wren Street Records** — a crate-dense record shop papered wall-to-wall with show flyers.
9. **Thornbury Hardware** — a dim, fragrant hardware store; everything is somewhere.
10. **Cove Co-op Grocery** — bulk bins, local honey, and a chalkboard of notices.
11. **Alder & Ash Apothecary** — a tincture-and-tea shop hung with drying herbs and blue glass bottles.

**Food & drink**
12. **The Salt Heron** — the nice seafood house on the water, white tablecloths and fogged windows.
13. **Red Alder Brewing** — a warm brewpub of long tables, trivia nights, and a copper kettle.
14. **Luna's Taquería** — a tiny, bustling taquería, the late-night favorite, string lights and a radio.
15. **Marionberry Bakery** — a dawn-lit bakery whose marionberry pie is a local argument-ender.

**Nature & outdoors**
16. **Halden Cove Beach** — a long gray-sand beach of driftwood forts, bonfire rings, and cold surf.
17. **Heron Marsh Boardwalk** — a plank boardwalk winding through a tidal bird marsh under low fog.
18. **Alder Park** — the town's green lung: big-leaf maples, a creek, and a dog-meet clearing.
19. **The Redwood Rim** — an old-growth grove at the town's edge where the light goes green and sound drops away.

**Institution**
20. **Halden Cove College** — a small fog-wrapped college of ivy-blurred brick; the town's culture engine.

### Cairn's Reach (5) — the Trinidad-model neighbor

21. **Cairn's Reach Lighthouse** — a short white memorial lighthouse on a wind-scoured bluff, a brass fog bell beside it.
22. **The Seaworthy** — a weathered café built out over the pier; chowder and steamed windows.
23. **Cairn's Reach Pier** — a creaking working pier of crab pots, gulls, and a hand-cranked boat hoist.
24. **Cairn Head Trail** — a steep switchback path up a grass-and-rock headland over a vertical drop to the sea.
25. **Tidepool Cove** — a hidden rocky cove of anemone pools reachable only at low tide.

---

## The cast (100 background characters)

Format: **# Name (age)** — role / affiliation · *education* · *politics* · household & ties. Minors flagged **[reference-only]**.

### Halden Cove

#### H1 — The Thornburys · *Driftwood Mercantile*
1. **Mabel Thornbury (68)** — owner, Driftwood Mercantile; widow; sharp-tongued matriarch who knows everyone's business · *high school* · *moderate-conservative, pragmatic* · mother of #2, grandmother of #4–5. *(existing seed character)*
2. **Jonah Thornbury (43)** — Mabel's son; stocks & delivers for the Mercantile; restores old trucks · *trade school* · *apolitical* · married to #3.
3. **Priya Thornbury (41)** — bookkeeper for several Commons shops · *BA accounting* · *center-left* · Jonah's wife, from a Keralan family.
4. **Devi Thornbury (12)** — marsh-bird obsessive **[minor — reference-only]**.
5. **Sam Thornbury (8)** — collects bottle caps **[minor — reference-only]**.

#### H2 — The Piersons · *dairy farm, out the farm road*
6. **Walt Pierson (54)** — dairy farmer; morning regular at the Mercantile · *high school* · *conservative, property-rights streak* · *(existing seed character)*.
7. **Carol Pierson (52)** — sells eggs & preserves at the co-op · *high school* · *conservative but softer* · Walt's wife.
8. **Tyler Pierson (23)** — works the farm, wants out; plays guitar at Red Alder · *some college (left)* · *libertarian-ish* · their son.
9. **Early Pierson (81)** — Walt's father; lives in the farmhouse; last-war stories · *grade school* · *old-guard conservative* · grandfather.

#### H3 — The Reyes–Luna household · *Luna's Taquería*
10. **Opal Reyes (71)** — retired schoolteacher; afternoon tea at the Mercantile; gentle meddler · *teaching college* · *progressive, civic-minded* · great-aunt to the Luna kids. *(existing seed character)*
11. **Marisol Luna (38)** — owns Luna's Taquería; Opal's niece · *culinary + business cert* · *progressive* · married to #12.
12. **Héctor Luna (40)** — line cook & fishermen's co-op liaison · *high school* · *center-left, union man*.
13. **Alice Luna (10)** — "lives up the lane"; quiet, watchful **[minor — reference-only]** · *(existing seed character)*.
14. **Beto Luna (15)** — skateboards the Commons; sketches **[minor — reference-only]**.

#### H4 — The Foggy Bean crowd
15. **Ira Vane (36)** — owns The Foggy Bean; grad student who never left · *MA philosophy (ABD)* · *progressive, overthinks it* · married to #16.
16. **Dawn Vane (35)** — barista, latte artist; runs the open mic · *art school* · *progressive*.
17. **"Pop" Ketch (77)** — retired fisherman; holds the corner table every morning · *grade school* · *conservative, salty* · father of the mayor (#45).

#### H5 — Harbor Light Books
18. **Edmund Pell (63)** — owns Harbor Light Books; widower; chess at the Commons · *BA history* · *classic liberal, bookish* · grandson of #100.

#### H6 — Halden Cove College
19. **Dr. Nadia Osei (49)** — professor of marine biology; leads the marsh restoration · *PhD* · *progressive, science-first* · sister of #77.
20. **Prof. Bernard Holt (66)** — emeritus; logging-lore crank · *PhD* · *contrarian, old-left-turned-skeptic* · estranged from #84.
21. **Jules Fontaine (20)** — art student; rents above the record store · *in college* · *radical-progressive, activist* · rooms with #66.
22. **Marcus Webb (21)** — business student; interns at the brewery · *in college* · *center-right, entrepreneurial*.
23. **Hana Watanabe (19)** — marine-bio student; works tidepool tours in Cairn's Reach · *in college* · *progressive, apolitical by exhaustion*.
24. **Coach Dell Rooney (58)** — college rowing coach; runs the harbor · *BA phys-ed* · *moderate* · father of #85.

#### H7 — Wren Street Records
25. **Sly Okafor (44)** — owns the record shop; DJs at Red Alder · *self-taught* · *left-libertarian* · uncle of #65.

#### H8 — Red Alder Brewing
26. **Greta Halden (47)** — owns Red Alder; of the town's founding family · *BS chemistry* · *moderate, business-pragmatic*.
27. **Tomás Ocampo (29)** — head brewer · *fermentation-science cert* · *progressive* · son of #88.
28. **Fiona Brae (26)** — bartender; grad student by day · *in college* · *progressive* · granddaughter of #74.

#### H9 — Cove Co-op & homestead
29. **River Sorensen (33)** — co-op manager; off-grid homesteader · *self-taught* · *deep-green progressive* · married to #30.
30. **Maggie Sorensen (31)** — goat farmer & cheesemaker · *BA environmental studies* · *green progressive*.
31. **Pat Oyelaran (55)** — co-op produce buyer; former city planner · *MA urban planning* · *center-left, wonky*.

#### H10 — Thornbury Hardware & the trades
32. **Gus Cairn (59)** — owns the hardware store (kept the old name); Cairn's Reach born · *high school* · *conservative* · father of #62, brother of #91.
33. **Benny Freitas (38)** — electrician; Azorean fishing family; coaches little league · *trade apprenticeship* · *moderate* · son of #87.
34. **Lupe Vargas (45)** — plumber; single mother · *trade school* · *center-left, tired of politics* · mother of #35–36.
35. **Ozzie Vargas (16)** — weekends at the hardware store **[minor — reference-only]**.
36. **Nena Vargas (13)** — draws comics **[minor — reference-only]**.

#### H11 — Bakery & apothecary
37. **Marian Dukes (57)** — owns Marionberry Bakery; up before the fog · *high school + baking* · *apolitical, churchgoing*.
38. **Celeste Ngo (34)** — owns Alder & Ash Apothecary; herbalist & doula · *BS botany* · *progressive, holistic*.
39. **Rosa Medeiros (72)** — retired cannery worker; the bakery's first customer daily; Portuguese widow · *grade school* · *conservative, devout* · mother of #69.

#### H12 — The Salt Heron
40. **Desmond Vane (61)** — owns The Salt Heron; Ira's uncle; dapper, exacting · *hospitality school* · *moderate*.
41. **Yuki Tran (40)** — executive chef; brilliant, competitive · *culinary institute* · *apolitical* · cousin of #99.
42. **Ginny Ashford (24)** — hostess; aspiring actress · *some college* · *progressive*.

#### H13 — Civic life
43. **Mayor Lorna Ketch (64)** — mayor; ran on the harbor economy; Pop's daughter · *BA public admin* · *moderate, coalition-builder*.
44. **Darnell Price (50)** — town clerk; quietly runs everything · *BA* · *center-left* · father of #86.
45. **Ruth Vane (68)** — head librarian; Ira & Desmond's aunt; stern, kind · *MLS* · *liberal*.
46. **Officer Hank Pell (42)** — town constable; Edmund's nephew; community-policing type · *academy + AA* · *moderate-conservative* · grandson of #100.
47. **Pastor Gil Amos (55)** — pastor; runs the food pantry · *divinity school* · *socially conservative, charitable* · brother of #97.

#### H14 — The Grange old guard
48. **"Old Tom" Vane (79)** — Grange president; prize-hog man · *grade school* · *conservative* · married to #49.
49. **Edith Vane (76)** — quilts; runs the harvest fair · *high school* · *conservative*.
50. **Clay Burrows (48)** — their nephew; grows marionberries & hops for Red Alder · *ag college* · *moderate*.

#### H15 — Young families around Alder Park
51. **Aaron Feld (36)** — stay-at-home dad; ex-software, "cashed out" · *BS comp-sci* · *centrist, privacy-nerd* · married to #52.
52. **Dr. Simone Feld (37)** — the town's GP; overworked · *MD* · *center-left*.
53. **Noa Feld (5)** — twin **[minor — reference-only]**.
54. **Remy Feld (5)** — twin **[minor — reference-only]**.
55. **Kayla Boone (27)** — single mom; barista at the Bean + night class · *in college* · *progressive, pragmatic* · mother of #56.
56. **Micah Boone (6)** — dinosaur phase **[minor — reference-only]**.
57. **Trish Mallory (44)** — midwife; prenatal classes at the Grange · *BSN* · *progressive* · married to #58.
58. **Dana Mallory (41)** — high-school science teacher; birdwatcher · *MEd* · *progressive*.
59. **Jo Mallory (9)** — their daughter (adopted) **[minor — reference-only]**.

#### H16 — Beach, marsh & outdoors
60. **Finn Cairn (30)** — runs the surf shack on the beach; Gus's son · *high school* · *libertarian, chill*.
61. **Sage Delacroix (25)** — marsh naturalist & kayak guide; works with Dr. Osei · *BS ecology* · *deep-green*.
62. **Capt. Elias Rook (68)** — retired merchant mariner; lives in a beached boat; tall tales · *grade school* · *unclassifiable, anarchic*.
63. **Bodhi Okafor (22)** — lifeguard & bonfire-ringleader; Sly's nephew · *some college* · *progressive*.

#### H17 — Students above the shops
64. **Theo Lund (20)** — barista & protest organizer; rooms with Jules · *in college* · *radical-left* · brother of #96.
65. **Wren Castellano (21)** — art student; muralist; leads the statue debate · *in college* · *progressive*.
66. **Dmitri Volkov (23)** — folklore grad student; collects town legends · *in college (MA)* · *apolitical, curious*.

#### H18 — Working folks
67. **Sal Medeiros (46)** — runs the harbor fish-market stall; Rosa's son · *high school* · *moderate, union*.
68. **Concha Serrano (52)** — housekeeper & Salt Heron prep cook; sends money home · *grade school* · *apolitical*.
69. **Dale Pruitt (39)** — mail carrier; knows every porch and dog · *high school* · *moderate, gossip conduit* · son of #70.
70. **Winnie Pruitt (66)** — crossing guard at the Commons; retired seamstress · *high school* · *conservative, sweet*.

#### H19 — Retirees & elders
71. **"Artie" Golden (84)** — retired teacher; Opal's old colleague; Edmund's chess rival; memory failing · *teaching college* · *liberal*.
72. **Hazel Brae (79)** — retired nurse; runs the knitting circle; Fiona's grandmother · *nursing diploma* · *moderate*.
73. **Stan Kowalski (73)** — retired logger; one arm; bitter-funny; distrusts the college · *high school* · *hard conservative, anti-environmentalist* · married to #74.
74. **Lillian Kowalski (70)** — peacemaker; bakes for the pantry · *high school* · *conservative, kind*.
75. **Bram Osei (52)** — disabled veteran; woodworker; sells at the market; Nadia's brother · *trade + VA rehab* · *moderate, skeptical of both sides*.
76. **Pearl Vane (88)** — the eldest Vane; lives at the marsh edge; everyone's "auntie" · *grade school* · *pre-political, folk-wise*.

#### H20 — Newcomers & transplants
77. **Oliver Chen (31)** — remote architect; moved for the fog; renovating a Victorian · *MArch* · *center-left, urbanist* · partner of #78.
78. **Priyanka "Pinky" Rao (29)** — yoga studio in the old cannery · *BA + yoga cert* · *progressive-spiritual*.
79. **Femi Abara (43)** — ER-nurse-turned-college-lecturer; recent city transplant · *MSN* · *center-left* · married to #80.
80. **Ngozi Abara (41)** — opens a West-African lunch cart by the pier · *BA* · *center-left*.
81. **Chidi Abara (14)** — math whiz, homesick **[minor — reference-only]**.

#### H21 — Odds & characters
82. **Birdie Holt (63)** — keeps bees; sells honey at the co-op; hermit; Bernard's estranged sister · *high school* · *off-grid apolitical*.
83. **Chuck Rooney (30)** — bartends at the Salt Heron; gambles; charming trouble; Coach's son · *high school* · *apolitical*.
84. **Imani Price (19)** — home from college; interning at Town Hall; Darnell's daughter · *in college* · *progressive*.
85. **Gordy Freitas (70)** — retired crab-boat captain; Portuguese club elder; Benny's father · *grade school* · *conservative*.
86. **Luz Ocampo (55)** — church organist & housecleaner; Tomás's mother · *grade school* · *devout, conservative*.
87. **Dr. Vernon Slack (58)** — the town dentist; amateur astronomer; dry · *DDS* · *libertarian* · married to #88.
88. **Marguerite Slack (54)** — realtor; drives the "development" debate · *BA* · *center-right, pro-growth*.
89. **Jin-Soo Park (36)** — runs the one-chair barbershop; everyone's confessor · *trade* · *moderate*.
90. **Tabitha Vane (27)** — Ruth's grandniece; substitute teacher & puppeteer · *BEd* · *progressive*.

### Cairn's Reach

#### C1 — The Reach
91. **Nils Cairn (72)** — ceremonial lighthouse keeper; Gus & Finn's uncle; a gruff landmark · *grade school* · *conservative, traditionalist*.
92. **Dory Freitas (49)** — owns The Seaworthy café; chowder queen; Benny's cousin · *high school* · *moderate*.
93. **Capt. Mina Rosa (51)** — commercial crabber; head of the fishermen's co-op; fierce · *high school* · *single-issue (fishing rights), otherwise populist* · mother of #94.
94. **Jonah Rosa (17)** — deckhand; wants college, she needs him on the boat **[minor — reference-only]**.
95. **Perry Vane (65)** — runs the Cairn's Reach pier & boat hoist; fourth Vane branch · *high school* · *conservative*.
96. **Astrid Lund (28)** — tidepool guide & marine artist; off-grid on the headland; Theo's sister · *BA* · *deep-green progressive*.
97. **Rev. Mercy Ames (60)** — tends the bluff chapel; weathered faith; Gil's sister · *divinity* · *socially conservative, compassionate*.
98. **Doc Halloran (68)** — the two towns' only large-animal & house-call vet; drives the coast road · *DVM* · *moderate, practical*.
99. **Sunny Tran (22)** — runs the roadside oyster shack between the towns; Yuki's cousin · *some college* · *apolitical*.
100. **"Granny" Pell (90)** — oldest soul in either town; born in the lighthouse; Edmund & Hank's grandmother; the living memory · *no formal schooling* · *pre-political*.

---

## Demographic shape (for balance checks)

- **Ages:** children 5–12 (7) · teens 13–17 (6) · students/young adults 18–29 (18) · 30s–40s working/young-family (26) · 50s–60s (22) · 70s+ elders (12). *(Approx; kids cluster in young-family households.)*
- **Minors (reference-only):** 12 — #4,5,13,14,35,36,53,54,56,59,81,94.
- **Politics:** radical/progressive-left, center-left, moderate, center-right, conservative, libertarian, single-issue, devout-conservative, and apolitical all represented; the college/co-op pull progressive, the fishing/logging/farming old families pull conservative.
- **Education:** PhD/professional (MD, DDS, DVM, MArch, MSN, MLS, MA/MEd) · BA/BS · trade & vocational · high school · grade-school elders · self-taught · current students.
- **Heritage:** a NorCal mix — Anglo founding/logging families, Portuguese/Azorean fishing families (Medeiros, Freitas, Rosa), Latino (Luna, Vargas, Ocampo, Serrano), South-/East-/Southeast-Asian (Nair, Rao, Watanabe, Tran, Ngo, Park, Chen), and African/diaspora (Osei, Oyelaran, Okafor, Abara).
- **Household types:** nuclear families, single parents, a same-sex couple, multi-generational households, widows/widowers, bachelors, student roommates, and off-grid hermits.

## Recurring surnames (family threads)

**Vane** (shopkeepers, librarian, Grange, pier — a sprawling clan), **Thornbury**, **Pierson**, **Luna/Reyes**, **Cairn**, **Freitas/Medeiros/Rosa** (the Portuguese fishing web), **Pell**, **Ketch**, **Vargas**, **Osei**, **Lund**, **Rooney**, **Brae**, **Price**, **Ocampo**, **Slack**, **Kowalski**, **Abara**, **Mallory**.
