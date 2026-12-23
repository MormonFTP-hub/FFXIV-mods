// The Metal Gear list: every game, its video(s), and chapter names written by hand to give nothing away.
// Chapter times are seconds from the start of the video. Used by build_data.js.
var KEFKA = "Movie cut by KefkaProduction: the cutscenes and radio conversations, with the playing in between " +
            "trimmed down to what the story needs and the boss fights kept.";

var GAMES = [
  {
    key: "mg1", title: "Metal Gear", year: 1987, story: 1995, kind: "main",
    blurb: "Where it all starts. A very old game with very little story: a few radio messages and one twist at the end. " +
           "Watch the first chapter and the last three if you are short on time.",
    versions: [{
      key: "play", id: "ehlAMTh42Ko", name: "Full playthrough", detail: "1 h 41 min", length: 6055,
      note: "Complete playthrough of the MSX2 game by Khonziel. There is no movie cut of this one because there is hardly any story to cut to.",
      chapters: [
        [0, "The mission begins"], [710, "First boss"], [1089, "The prisoner you came for"], [1164, "Second boss"],
        [2122, "Third boss"], [2494, "The rooftop"], [2724, "The courtyard"], [2858, "The gate"],
        [3437, "The fire room"], [3695, "The scientist"], [4030, "The machine guard"], [4422, "A second rescue"],
        [5392, "The last guard"], [5753, "The weapon"], [5859, "Final boss"], [5928, "Ending"]
      ]
    }]
  },
  {
    key: "mg2", title: "Metal Gear 2: Solid Snake", year: 1990, story: 1999, kind: "main",
    blurb: "The second MSX2 game, and the first with a real story. Much of what the later games talk about happens here.",
    versions: [{
      key: "movie", id: "uTSD26CZEJo", name: "Movie cut", detail: "1 h 5 min", length: 3900, approx: true,
      note: KEFKA,
      chapters: [
        [0, "Opening"], [330, "Infiltration"], [540, "First encounter"], [690, "The jungle"], [780, "A prisoner found"],
        [1080, "A chase"], [1200, "The desert"], [1410, "An ambush"], [1500, "The doctor"], [1740, "A guide"],
        [2100, "The bridge"], [2400, "Closing in"], [2580, "The laboratory"], [2850, "The machine"],
        [3030, "Old friends"], [3180, "The man in charge"], [3300, "Escape and ending"]
      ]
    }]
  },
  {
    key: "mgs1", title: "Metal Gear Solid", year: 1998, story: 2005, kind: "main",
    blurb: "The PlayStation classic and the usual starting point. If you only watch one, watch this one.",
    versions: [
      {
        key: "movie", id: "MeYbHWQrM9A", name: "Movie cut", detail: "4 hours · recommended", length: 14406,
        note: KEFKA + " The lines are subtitled in the picture. Best quality is 720p, which is plenty for a 1998 game.",
        chapters: [
          [0, "Opening"], [261, "The dock"], [404, "Heliport"], [803, "The first cell"], [1216, "Cell block"],
          [1479, "Armory"], [1801, "Armory, afterwards"], [2216, "A new voice on the radio"], [2722, "The canyon"],
          [3066, "The lab"], [3497, "A long talk in the lab"], [4024, "Meeting up"], [4417, "Commander's room"],
          [4704, "The caves"], [5213, "Underground passage"], [5683, "Captured"], [6223, "Medical room"],
          [6676, "Holding cell"], [7113, "Getting out"], [7431, "Communications tower"], [7760, "The rooftop"],
          [8047, "Snowfield"], [8568, "Leaving the snowfield"], [8831, "The warehouse"], [9234, "Going underground"],
          [9648, "The hangar"], [10991, "The machine"], [11348, "The machine, continued"], [11806, "Last stand"],
          [13022, "Escape and ending"]
        ]
      },
      {
        key: "full", id: "PiDPxyMa_A4", name: "Full playthrough", detail: "7 hours · sharp 4K", length: 25608,
        note: "Complete playthrough by Oddman Games: the whole game played from start to end with nothing cut, " +
              "no talking over it, in sharp 4K. Pick this one if you want to see all the sneaking as well as the story.",
        chapters: [
          [0, "Start-up and menus"], [365, "The game begins"], [2291, "A new ally"], [2986, "First boss"],
          [4874, "The canyon"], [5674, "The lab"], [6250, "A long talk in the lab"], [7787, "Commander's room"],
          [10286, "Underground passage"], [15227, "The rooftop"], [16296, "Snowfield"], [17898, "The warehouse"],
          [22585, "The machine"], [24071, "Last stand"], [24629, "Escape and ending"]
        ]
      }
    ]
  },
  {
    key: "mgs2", title: "Metal Gear Solid 2: Sons of Liberty", year: 2001, story: 2007, kind: "main",
    blurb: "Two years after the first game. Starts on a tanker, then moves somewhere else entirely.",
    versions: [{
      key: "movie", id: "I5AunfmI8bs", name: "Movie cut", detail: "5 h 22 min", length: 19313,
      note: KEFKA,
      chapters: [
        [0, "Opening"], [243, "Boarding the tanker"], [490, "Trouble on deck"], [804, "A fight on deck"],
        [1039, "The holds"], [1571, "A double-cross"], [1816, "Going down"], [2100, "Two years later"],
        [2696, "The new mission"], [2888, "Arrival at the plant"], [3346, "The enemy shows itself"],
        [3724, "A stranger helps"], [4207, "A strange display"], [4551, "Bomb disposal"], [4966, "The last bomb"],
        [5601, "The heliport"], [6206, "A second meeting"], [6840, "The hostages"], [7415, "The man they came for"],
        [7768, "The flooded section"], [8320, "Getting ready"], [8702, "Against the machines"], [9272, "Answers"],
        [10555, "Ending"]
      ]
    }]
  },
  {
    key: "mgs3", title: "Metal Gear Solid 3: Snake Eater", year: 2004, story: 1964, kind: "main",
    blurb: "Goes back to 1964, to the beginning of the whole story. Needs nothing from the earlier games to follow.",
    versions: [{
      key: "movie", id: "zndcY57Tijo", name: "Movie cut", detail: "4 h 21 min", length: 15645, approx: true,
      note: KEFKA,
      chapters: [
        [0, "Opening: the drop"], [660, "Radio briefing"], [960, "The scientist"], [1860, "The rope bridge"],
        [2640, "One week later"], [3000, "Back into the jungle"], [3360, "A contact arrives"], [3960, "Pressing on"],
        [4380, "The cave"], [4560, "The research lab"], [5460, "The old forest"], [5940, "The long ladder"],
        [6480, "The fortress"], [6840, "Fire in the tunnels"], [7200, "Inside the fortress"], [7800, "Captured"],
        [8640, "The cell"], [9120, "The river"], [9600, "Behind the waterfall"], [10200, "The hangar"],
        [11040, "The chase"], [12000, "The lake shore"], [12180, "The field of flowers"], [13440, "The flight out"],
        [14400, "The tape"], [14580, "Ceremony and credits"]
      ]
    }, {
      key: "full", id: "1uGT2J-_Kt0", name: "Full playthrough", detail: "9 hours · sharp 4K",
      note: "Complete playthrough of the original game by Shirrako: nothing cut, no talking over it, in sharp 4K. Pick this one if you want the sneaking and the boss fights in full."
    }]
  },
  {
    key: "po", title: "Metal Gear Solid: Portable Ops", year: 2006, story: 1970, kind: "partly",
    blurb: "A handheld game set six years after Snake Eater. Only its broad events count in the later games, so it is fine to skip.",
    versions: [{
      key: "movie", id: "5ljUp_4Crf0", name: "Movie cut", detail: "1 h 57 min", length: 7033,
      note: KEFKA,
      chapters: [
        [0, "Opening: the cell"], [208, "Escape and briefing"], [472, "Finding allies"], [1266, "The laboratory"],
        [1591, "What is really happening"], [2024, "An old comrade"], [2640, "The leader"],
        [3151, "What they are building"], [4044, "The prototype"], [4487, "A change of sides"],
        [5273, "The final stand"], [6279, "Afterwards"]
      ]
    }]
  },
  {
    key: "mgs4", title: "Metal Gear Solid 4: Guns of the Patriots", year: 2008, story: 2014, kind: "main",
    blurb: "The end of Solid Snake's story. It answers nearly everything, so watch it after 1, 2 and 3.",
    versions: [{
      key: "movie", id: "fPbNi_UxNBw", name: "Movie cut", detail: "7 h 41 min", length: 27681, approx: true,
      note: KEFKA + " This game has the longest cutscenes of the series; the five acts make natural places to stop.",
      chapters: [
        [0, "Act 1: A war zone"], [660, "How it started"], [960, "On the plane"], [1560, "Through the ruins"],
        [1860, "The arms dealer"], [2640, "Old friends"], [3180, "The ambush"], [3900, "The target"], [4200, "Debrief"],
        [4440, "Act 2: The jungle"], [5100, "The road in"], [5880, "The research lab"], [6000, "A doctor's story"],
        [7020, "Fight in the lab"], [7620, "Tracking"], [7860, "The chase"], [8760, "Aboard the plane"],
        [9360, "Act 3: The briefing"], [9780, "A city at night"], [10500, "The church"], [11580, "The escape"],
        [12000, "The tower"], [12600, "The riverside"],
        [14280, "Act 4: The briefing"], [15240, "Return to the snow"], [15960, "The snowfield"],
        [16500, "Inside the old base"], [16800, "Reunion underground"], [17400, "The hangar"],
        [17760, "Machine against machine"],
        [18360, "Act 5: The briefing"], [19320, "Boarding"], [19860, "The command center"], [20700, "The corridor"],
        [21780, "The server room"], [22620, "On top of the ship"],
        [23520, "Epilogue: Afterwards"], [24600, "The airfield"], [25260, "The graveyard"], [26880, "Credits"]
      ]
    }]
  },
  {
    key: "pw", title: "Metal Gear Solid: Peace Walker", year: 2010, story: 1974, kind: "main",
    blurb: "Ten years after Snake Eater, in Central America. Told mostly as moving comic panels. Leads straight into Metal Gear Solid V.",
    versions: [{
      key: "movie", id: "9Cy7E76mBL0", name: "Movie cut", detail: "3 h 11 min", length: 11463, approx: true,
      note: KEFKA + " Includes the second, true ending after the first credits.",
      chapters: [
        [0, "Opening: visitors on the beach"], [960, "Arrival"], [1260, "Into the jungle"], [1800, "New allies"],
        [2460, "The supply base"], [3000, "The first machine"], [3300, "The plans"], [3600, "The mountain"],
        [4200, "The scientist"], [4680, "The second machine"], [4860, "The quarry"], [5400, "Across the border"],
        [6000, "Closing in"], [6300, "The base at night"], [7200, "The launch site"], [7800, "Peace Walker"],
        [8580, "The last appeal"], [9000, "The lake"], [9480, "First ending and credits"], [9660, "Afterwards"],
        [10200, "The final fight"], [10500, "True ending"], [10800, "Credits"]
      ]
    }]
  },
  {
    key: "mgr", title: "Metal Gear Rising: Revengeance", year: 2013, story: 2018, kind: "side",
    blurb: "A sword-fighting spin-off set after Metal Gear Solid 4. A side story: fun, loud, and not needed for anything else.",
    versions: [{
      key: "movie", id: "yy37T18jceE", name: "Movie cut", detail: "2 h 27 min", length: 8797,
      note: KEFKA,
      chapters: [
        [0, "The meeting"], [128, "The attack"], [401, "The enemy explains"], [693, "First duel"], [1081, "The lab"],
        [1437, "Machines that think"], [1715, "Second duel"], [2188, "The sewers"], [2695, "What is really going on"],
        [2986, "The man behind it"], [3248, "A change of heart"], [3415, "Third duel"], [3990, "Letting go"],
        [4528, "The tower"], [5024, "The race"], [5570, "The desert duel"], [6160, "The air base"],
        [6457, "The final fight"], [7884, "Afterwards"]
      ]
    }]
  },
  {
    key: "gz", title: "Metal Gear Solid V: Ground Zeroes", year: 2014, story: 1975, kind: "main",
    blurb: "A short prologue to The Phantom Pain, set a few months after Peace Walker. One night, one camp.",
    versions: [{
      key: "movie", id: "s4UxP_8eFU8", name: "Movie cut", detail: "1 h 23 min", length: 4993, approx: true,
      note: KEFKA + " The story ends at about 42 minutes; the rest is credits and the cassette tapes found in the game.",
      chapters: [
        [0, "Opening"], [450, "Landing"], [540, "Into the camp"], [900, "The cages"], [1200, "A tape"],
        [1290, "Toward the main building"], [1680, "The boiler room"], [1980, "Getting out"],
        [2100, "The flight back"], [2400, "Home"], [2550, "Credits and aftermath"], [3300, "Extra: the cassette tapes"]
      ]
    }]
  },
  {
    key: "tpp", title: "Metal Gear Solid V: The Phantom Pain", year: 2015, story: 1984, kind: "main",
    blurb: "Nine years after Ground Zeroes. The last game made, and the bridge back to the very first Metal Gear.",
    versions: [{
      key: "movie", id: "fvqeEYEtXAk", name: "Movie cut", detail: "9 h 3 min", length: 32592, approx: true,
      note: KEFKA + " A lot of this game's story is told on cassette tapes, which are included. " +
            "The last part is the ending that was never finished, shown from the released footage.",
      chapters: [
        [0, "Before it begins"], [322, "Prologue: The hospital"], [1800, "Prologue: Fire"], [2640, "Prologue: The road"],
        [3201, "Chapter 1 begins"], [3360, "Afghanistan"], [3720, "The first rescue"], [4200, "A new home"],
        [4620, "A stray"], [4800, "Night work"], [5400, "The ruins"], [6120, "A new arrival at base"],
        [6360, "The engineer"], [6960, "Something enormous"], [7440, "The next job"], [7800, "Africa"],
        [8880, "The mine"], [9300, "Questions at base"], [9420, "Back in the field"], [10080, "Between missions"],
        [10380, "Night raid"], [10620, "Trouble at home"], [11160, "The savanna"], [11640, "The old man"],
        [12120, "The airport"], [12600, "Flying north"], [12780, "The enemy's base"], [14100, "Fire and steel"],
        [15000, "The end of the chase"], [15240, "Coming home"], [15600, "Credits"],
        [16165, "Chapter 2 begins"], [16500, "Loose ends"], [17280, "The children"], [17940, "A theft"],
        [18360, "Tapes and suspicions"], [19020, "The quarantine platform"], [19980, "Funeral"], [20460, "The trial"],
        [20820, "More tapes"], [21600, "A missing friend"], [22200, "The desert at night"], [23340, "Credits"],
        [23520, "A room on the base"], [24360, "The last tapes"], [25320, "The truth"], [26820, "Final credits"],
        [27636, "Chapter 3: the unfinished ending"], [31440, "Closing credits"]
      ]
    }]
  }
];

module.exports = GAMES;
