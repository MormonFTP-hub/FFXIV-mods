// Every series except Metal Gear. Used by build_data.js, which adds each video's length,
// chapter marks and gameplay stretches from videos.json.
//
// entry:   { key, title, year, story (label, optional), rank (story order), kind ("main" | "partly" | "side"),
//            blurb, versions: [{ key, id, name, note }] }
// show:    { key, title, year, rank, show: "anime series" | "film" | ..., blurb, links: [{ label, url }] }
//          A show has no video on the page: it is a card that says what it is and where to find it.
const where = (title) => ({ label: "Find where to watch it", url: "https://www.justwatch.com/us/search?q=" + encodeURIComponent(title) });
const yt = (label, q) => ({ label, url: "https://www.youtube.com/results?search_query=" + encodeURIComponent(q) });

const CUT = "Every cutscene in order, with the playing in between left out.";
const VOICED = "Every voiced cutscene of the main story, in order. Scenes without voice acting are left out, so now and then the story skips a step.";
const FULL = "The whole game played start to finish, nothing cut and nobody talking over it.";

module.exports = [
  {
    key: "zoe", name: "Zone of the Enders", theme: "zoe",
    about: "Giant robots around Jupiter and Mars, from the Metal Gear team. Two games, a handheld side game and two anime.",
    entries: [
      { key: "idolo", title: "2167 Idolo", year: 2001, story: "2167", rank: 1, show: "anime film",
        blurb: "A one-hour prequel film set five years before the first game. Not needed, but it explains where the robots came from.",
        links: [where("Zone of the Enders 2167 Idolo")] },
      { key: "zoe1", title: "Zone of the Enders", year: 2001, story: "2172", rank: 2, kind: "main",
        blurb: "A boy on a space colony ends up in the cockpit of a machine everyone is fighting over. Short: an evening's watch.",
        versions: [
          { key: "movie", id: "kKLt5jd0tHU", name: "All cutscenes", note: CUT + " By Gamer's Little Playground, in 4K." },
          { key: "full", id: "DCE3GLlXBHQ", name: "Full playthrough", note: FULL + " By Lacry." }
        ] },
      { key: "fom", title: "The Fist of Mars", year: 2001, story: "2173", rank: 3, kind: "side", show: "handheld game",
        blurb: "A Game Boy Advance strategy game told like a visual novel, set on Mars between the two main games. Nobody has cut it into a single video; it only exists as many-part playthroughs.",
        links: [yt("Search YouTube for a playthrough", "Zone of the Enders The Fist of Mars playthrough")] },
      { key: "dolores", title: "Dolores, i", year: 2001, story: "2173", rank: 4, show: "anime series",
        blurb: "A 26-episode series about a space trucker and a very polite war machine, set between the two games. Its own story with its own cast.",
        links: [where("Zone of the Enders Dolores i")] },
      { key: "zoe2", title: "The 2nd Runner", year: 2003, story: "2174", rank: 5, kind: "main",
        blurb: "Two years later, on Mars. The one people remember; it finishes the story the first game started.",
        versions: [
          { key: "movie", id: "ZYbHd4f7iLM", name: "Movie cut", note: "A movie cut by TheArcaneWiz: the cutscenes with the fights trimmed short." },
          { key: "full", id: "Uj7UMpC-f6c", name: "Full playthrough", note: FULL + " By Lacry." }
        ] }
    ]
  },
  {
    key: "sonic", name: "Sonic Adventure", theme: "sonic",
    about: "The two Dreamcast games, and the anime that retells them.",
    entries: [
      { key: "sa1", title: "Sonic Adventure", year: 1998, rank: 1, kind: "main",
        blurb: "Six characters, six stories that cross each other, and one last story that ties them up.",
        versions: [
          { key: "movie", id: "gt43J8aBj2Y", name: "Movie cut", note: "A movie cut by C.Funk99 that puts the six stories into one running order." },
          { key: "all", id: "ucUJKGU7tl0", name: "All cutscenes", note: CUT + " Every character's story one after the other, by Gamer's Little Playground." },
          { key: "full", id: "fzGn-OEW2oM", name: "Full playthrough", note: FULL + " By FCPlaythroughs." }
        ] },
      { key: "sa2", title: "Sonic Adventure 2", year: 2001, rank: 2, kind: "main",
        blurb: "Told twice, once from each side, and then finished in a last story.",
        versions: [
          { key: "movie", id: "_9rIND08eHM", name: "All cutscenes", note: CUT + " Hero story, Dark story, then the last story. By Gamer's Little Playground." },
          { key: "full", id: "_TaDj1R7gL8", name: "Full playthrough", note: FULL + " All three stories, in 4K, by Nintendo Utopia." }
        ] },
      { key: "sonicx", title: "Sonic X", year: 2003, rank: 3, show: "anime series",
        blurb: "A 78-episode anime. Episodes 27 to 32 retell Sonic Adventure and episodes 33 to 38 retell Sonic Adventure 2. The studio has put the series on its own YouTube channel.",
        links: [{ label: "Episode 1 on the studio's channel", url: "https://www.youtube.com/watch?v=9CGih4gMRlk" }, yt("Find the Adventure episodes there", "Sonic X episode 27 TMS official")] }
    ]
  },
  {
    key: "jak", name: "Jak and Daxter", theme: "jak",
    about: "Six games. The first is a bright cartoon; the second changes the tone completely.",
    entries: [
      { key: "jak1", title: "The Precursor Legacy", year: 2001, rank: 1, kind: "main",
        blurb: "A silent boy, his loud friend who gets turned into an animal, and a walk across the world to fix it.",
        versions: [
          { key: "movie", id: "cmasYqFovDw", name: "All cutscenes", note: CUT + " By Cylux Trashheart." },
          { key: "full", id: "ZydPAt-pkgc", name: "Full playthrough", note: FULL + " By Loopy Longplays." }
        ] },
      { key: "daxter", title: "Daxter", year: 2006, rank: 2, kind: "side",
        blurb: "What Daxter was doing during the two years that pass at the start of Jak II. Made later; fine to watch in release order.",
        versions: [{ key: "movie", id: "6YFQUmFbsew", name: "All cutscenes", note: CUT + " By Gamer's Little Playground." }] },
      { key: "jak2", title: "Jak II", year: 2003, rank: 3, kind: "main",
        blurb: "The heroes land somewhere much worse, and Jak finally has something to say.",
        versions: [
          { key: "movie", id: "LXrALvaQIGI", name: "All cutscenes", note: CUT + " By Gamer's Little Playground, in 4K." },
          { key: "full", id: "u_--FH5iGCk", name: "Full playthrough", note: FULL + " By SourceSpy91." }
        ] },
      { key: "jak3", title: "Jak 3", year: 2004, rank: 4, kind: "main",
        blurb: "Thrown out of the city and into the desert. Ends the trilogy and answers its oldest question.",
        versions: [
          { key: "movie", id: "HzuhIED3Prc", name: "All cutscenes", note: CUT + " By Gamer's Little Playground, in 4K." },
          { key: "full", id: "PLIWS4QDc6Q", name: "Full playthrough", note: FULL + " By SourceSpy91." }
        ] },
      { key: "jakx", title: "Jak X: Combat Racing", year: 2005, rank: 5, kind: "side",
        blurb: "A racing game with a real story, set a year after Jak 3.",
        versions: [{ key: "movie", id: "XpadT9QS9bQ", name: "All cutscenes", note: CUT + " By Gamer's Little Playground." }] },
      { key: "jaklf", title: "The Lost Frontier", year: 2009, rank: 6, kind: "side",
        blurb: "A handheld follow-up made by a different studio. Optional.",
        versions: [{ key: "movie", id: "7l0dz_wmHNE", name: "All cutscenes", note: CUT + " By Gamer's Little Playground." }] }
    ]
  },
  {
    key: "diablo", name: "Diablo", theme: "diablo",
    about: "Most of this story is told in a handful of famous cinematics, so the early games are very short to watch.",
    entries: [
      { key: "d1", title: "Diablo", year: 1997, rank: 1, kind: "main",
        blurb: "A town, a cathedral, and something underneath it. Seven minutes of cinematics is all the story the game shows.",
        versions: [{ key: "movie", id: "0aMkkf8-i-U", name: "All cinematics", note: "The opening and ending cinematics, by Nox." }] },
      { key: "d2", title: "Diablo II and Lord of Destruction", year: 2000, rank: 2, kind: "main",
        blurb: "A wanderer heads east and a witness follows him. Told in six cinematics that still hold up.",
        versions: [{ key: "movie", id: "RIW5LguE49Y", name: "All cinematics", note: "All the cinematics of acts one to five, from the 2021 remaster, by Dash Star Games." }] },
      { key: "wrath", title: "Wrath", year: 2012, rank: 0, show: "animated short",
        blurb: "A seven-minute hand-drawn short about a war long before the games. Made to promote Diablo III.",
        links: [yt("Find it on YouTube", "Diablo III Wrath animated short")] },
      { key: "d3", title: "Diablo III", year: 2012, rank: 3, kind: "main",
        blurb: "Twenty years later a star falls on the old cathedral.",
        versions: [{ key: "movie", id: "395rWKvtPik", name: "All cinematics", note: "The cinematics of the game in order, in 4K, by Whispering Hawk. The expansion is the next entry." }] },
      { key: "d3ros", title: "Diablo III: Reaper of Souls", year: 2014, rank: 4, kind: "main",
        blurb: "The expansion, picking up right where the game stops.",
        versions: [{ key: "movie", id: "jxS82uE-t8Q", name: "Full story", note: "The expansion's story with its in-game conversations as well as the cinematics, by Dash Star Games." }] },
      { key: "d4", title: "Diablo IV", year: 2023, rank: 5, kind: "main",
        blurb: "Fifty years on. A new threat with an old family tie.",
        versions: [{ key: "movie", id: "HoJ4VPWC4_s", name: "All cutscenes", note: CUT + " By GameClips, in 4K." }] },
      { key: "d4voh", title: "Diablo IV: Vessel of Hatred", year: 2024, rank: 6, kind: "main",
        blurb: "The first expansion: into the jungle after someone who walked away at the end of the game.",
        versions: [{ key: "movie", id: "1k3jODzNiGM", name: "All cutscenes", note: CUT + " By GameClips, in 4K." }] },
      { key: "d4loh", title: "Diablo IV: Lord of Hatred", year: 2026, rank: 7, kind: "main",
        blurb: "The second expansion, continuing straight on from Vessel of Hatred.",
        versions: [{ key: "movie", id: "ZWc5ujaHq0Q", name: "All cutscenes", note: CUT + " By GameClips, in 4K." }] }
    ]
  },
  {
    key: "sc", name: "StarCraft", theme: "sc",
    about: "Three peoples, one long war. The first game's story is mostly told in mission briefings, which these videos include.",
    entries: [
      { key: "sc1", title: "StarCraft and Brood War", year: 1998, rank: 1, kind: "main",
        blurb: "The original game and its expansion in one sitting: six campaigns that follow straight on from each other.",
        versions: [{ key: "movie", id: "1O3q2Q_xZj4", name: "Movie cut", note: "The briefings, in-mission conversations and cinematics of both the game and Brood War, from the 2017 remaster, by iampanax." }] },
      { key: "wol", title: "StarCraft II: Wings of Liberty", year: 2010, rank: 2, kind: "main",
        blurb: "Four years later, a rebel with a grudge and a bottle.",
        versions: [{ key: "movie", id: "HWXFVv69YBU", name: "All cutscenes", note: CUT + " By Cinema Forge." }] },
      { key: "hots", title: "StarCraft II: Heart of the Swarm", year: 2013, rank: 3, kind: "main",
        blurb: "Carries straight on, from the other side.",
        versions: [{ key: "movie", id: "su9DxXSLELA", name: "All cutscenes", note: CUT + " By iampanax." }] },
      { key: "lotv", title: "StarCraft II: Legacy of the Void", year: 2015, rank: 4, kind: "main",
        blurb: "The third people's turn, and the end of the war.",
        versions: [{ key: "movie", id: "m8hbC-k17i0", name: "All cutscenes", note: CUT + " Includes the short epilogue. By Gamer's Little Playground." }] },
      { key: "nova", title: "StarCraft II: Nova Covert Ops", year: 2016, rank: 5, kind: "side",
        blurb: "A smaller spy story set a few years after the war.",
        versions: [{ key: "movie", id: "dFDB3uSDUDw", name: "All cutscenes", note: CUT + " By Gamer's Little Playground." }] }
    ]
  },
  {
    key: "ff14", name: "Final Fantasy XIV", theme: "ff14",
    about: "One continuous story told over more than ten years, so it has to be watched in order. Each expansion is followed by patches that finish it and set up the next.",
    entries: [
      { key: "arr", title: "A Realm Reborn", year: 2013, rank: 1, kind: "main",
        blurb: "Where it starts: a newcomer, three city-states and an empire at the border.",
        versions: [{ key: "voiced", id: "V_7guKvwKBM", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "arrp", title: "A Realm Reborn: the patches", year: 2014, rank: 2, kind: "main",
        blurb: "The story between the first game and the first expansion. Do not skip it; the ending matters.",
        versions: [{ key: "voiced", id: "DdGfUIvQ4kc", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "hw", title: "Heavensward", year: 2015, rank: 3, kind: "main",
        blurb: "North, into a city that has been at war for a thousand years.",
        versions: [{ key: "voiced", id: "TGpxHoLvIZ8", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "hwp", title: "Heavensward: the patches", year: 2016, rank: 4, kind: "main",
        blurb: "Finishes the war and opens the next one.",
        versions: [{ key: "voiced", id: "1uG1Ir2STag", name: "Voiced cutscenes", note: VOICED + " By Aphelion Light." }] },
      { key: "sb", title: "Stormblood", year: 2017, rank: 5, kind: "main",
        blurb: "Two occupied countries on opposite sides of the world.",
        versions: [{ key: "voiced", id: "dQWo4ts0FxM", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "sbp", title: "Stormblood: the patches", year: 2018, rank: 6, kind: "main",
        blurb: "The aftermath, and a strange call for help.",
        versions: [{ key: "voiced", id: "-2RkmXPLBgE", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "shb", title: "Shadowbringers", year: 2019, rank: 7, kind: "main",
        blurb: "Another world entirely. The one most people call the best.",
        versions: [{ key: "voiced", id: "-f8ycjRk4PI", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "shbp", title: "Shadowbringers: the patches", year: 2020, rank: 8, kind: "main",
        blurb: "Loose ends, and the road to the finale.",
        versions: [{ key: "voiced", id: "dqxtyaAryaM", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "ew", title: "Endwalker", year: 2021, rank: 9, kind: "main",
        blurb: "The end of the story that began in A Realm Reborn.",
        versions: [{ key: "voiced", id: "aXvoMNUoML4", name: "Voiced cutscenes", note: VOICED + " By Bwana. Very long: almost sixteen hours." }] },
      { key: "ewp", title: "Endwalker: the patches", year: 2022, rank: 10, kind: "main",
        blurb: "A new, smaller adventure after the ending.",
        versions: [{ key: "voiced", id: "DAt_25lcY8k", name: "Voiced cutscenes", note: VOICED + " By Bwana." }] },
      { key: "dt1", title: "Dawntrail, part 1", year: 2024, rank: 11, kind: "main",
        blurb: "A fresh start across the western sea.",
        versions: [{ key: "voiced", id: "dkDpOuWTKqE", name: "Voiced cutscenes", note: VOICED + " By FFXIV Archived." }] },
      { key: "dt2", title: "Dawntrail, part 2", year: 2024, rank: 12, kind: "main",
        blurb: "The second half of the expansion. Its patches are not on Story Watch yet.",
        versions: [{ key: "voiced", id: "5_l65ZMKjek", name: "Voiced cutscenes", note: VOICED + " By FFXIV Archived." }] },
      { key: "dad", title: "Dad of Light", year: 2017, rank: 5.5, show: "live-action series",
        blurb: "An eight-episode drama about a son who plays the game with his father without telling him who he is. Not part of the story; a sweet thing to watch next to it.",
        links: [where("Final Fantasy XIV Dad of Light")] }
    ]
  },
  {
    key: "ff6", name: "Final Fantasy VI", theme: "ff6",
    about: "One game, with no sequels and no anime. All of its story is in the game itself.",
    entries: [
      { key: "ff6", title: "Final Fantasy VI", year: 1994, rank: 1, kind: "main",
        blurb: "An empire, a girl who can use magic, and a cast of fourteen. The story is told in the game's own little scenes rather than in cutscenes.",
        versions: [
          { key: "movie", id: "buaRktx7gss", name: "Story cut", note: "The story scenes cut together from the PlayStation version, by Devil_Slayer Productions." },
          { key: "full", id: "wD0UlTTfZNk", name: "Full playthrough", note: FULL + " The Pixel Remaster in 4K, by Nintendo Utopia." }
        ] }
    ]
  },
  {
    key: "ff7", name: "Final Fantasy VII", theme: "ff7",
    about: "The 1997 game, the films and spin-offs made around it, and the new retelling. Start with the original.",
    entries: [
      { key: "cc", title: "Crisis Core", year: 2007, rank: 1, kind: "main",
        blurb: "A prequel about a soldier a few years before the main game. Made later, and best watched after the original because it gives its surprises away.",
        versions: [{ key: "movie", id: "95r2ih88RWU", name: "All cutscenes", note: CUT + " From the 2022 remaster, by Gamer's Little Playground." }] },
      { key: "lo", title: "Last Order", year: 2005, rank: 2, show: "anime short",
        blurb: "A 25-minute anime that retells one night from the past in its own way. Only loosely counted as part of the story.",
        links: [where("Last Order Final Fantasy VII")] },
      { key: "ff7", title: "Final Fantasy VII", year: 1997, rank: 3, kind: "main",
        blurb: "The original. Everything else in this series leans on it.",
        versions: [
          { key: "movie", id: "STYPVr8IQj4", name: "Movie cut", note: "All the cutscenes and dialogue with the battles shortened, by StreamLine Gaming." },
          { key: "long", id: "YQrf5ilUj4w", name: "Longer cut", note: "A longer cut that keeps more of the game between the scenes, by Dansg08." }
        ] },
      { key: "ac", title: "Advent Children", year: 2005, rank: 4, show: "film",
        blurb: "A feature film set two years after the game. The longer version, Advent Children Complete, is the one to pick.",
        links: [where("Final Fantasy VII Advent Children")] },
      { key: "doc", title: "Dirge of Cerberus", year: 2006, rank: 5, kind: "side",
        blurb: "A shooter starring one of the quieter party members, set a year after the film.",
        versions: [{ key: "movie", id: "SyeAD1NKnVw", name: "All cutscenes", note: CUT + " By RandomBlackGamer." }] },
      { key: "remake", title: "Final Fantasy VII Remake", year: 2020, rank: 6, kind: "main",
        blurb: "The first part of the new telling. It covers the opening hours of the original and knows you have seen it.",
        versions: [{ key: "movie", id: "eNFNBA4HJwQ", name: "All cutscenes", note: CUT + " By Gamer's Little Playground, in 4K." }] },
      { key: "inter", title: "Remake: Episode INTERmission", year: 2021, rank: 7, kind: "side",
        blurb: "A short side story that runs alongside the end of Remake.",
        versions: [{ key: "movie", id: "OXWq4vD7jWg", name: "All cutscenes", note: CUT + " By Gamer's Little Playground." }] },
      { key: "rebirth", title: "Final Fantasy VII Rebirth", year: 2024, rank: 8, kind: "main",
        blurb: "The second part of the new telling. The third part is not out yet.",
        versions: [{ key: "movie", id: "3feSS-IjK58", name: "All cutscenes", note: CUT + " By GamersPrey, in 4K." }] }
    ]
  },
  {
    key: "ffx", name: "Final Fantasy X", theme: "ffx",
    about: "The game, a short film that bridges to the sequel, and the sequel.",
    entries: [
      { key: "ffx", title: "Final Fantasy X", year: 2001, rank: 1, kind: "main",
        blurb: "A sports star is thrown a thousand years from home and joins a pilgrimage.",
        versions: [{ key: "movie", id: "LzpTMmlR6G0", name: "Movie cut", note: "A long cut that keeps the travelling and the key fights between the scenes, by Dansg08." }] },
      { key: "calm", title: "Eternal Calm", year: 2002, rank: 2, kind: "side",
        blurb: "A fourteen-minute scene set two years later that sets up the sequel.",
        versions: [{ key: "movie", id: "LIz249S9Ky4", name: "Whole scene", note: "The whole scene from the HD version, by R3D Gaming." }] },
      { key: "ffx2", title: "Final Fantasy X-2", year: 2003, rank: 3, kind: "main",
        blurb: "Two years on, with a much lighter mood and one question left over from the first game.",
        versions: [{ key: "movie", id: "aPHs7kduaIQ", name: "Movie cut", note: "A long cut with the playing between the scenes kept, by Dansg08." }] }
    ]
  },
  {
    key: "chrono", name: "Chrono Trigger", theme: "chrono",
    about: "The time-travel classic, and the sequel that takes place in a different corner of the same world.",
    entries: [
      { key: "ct", title: "Chrono Trigger", year: 1995, rank: 1, kind: "main",
        blurb: "A boy bumps into a girl at a fair and ends up travelling through all of history. Its story happens in the playing, so there is no cutscene movie of it.",
        versions: [
          { key: "full", id: "083D9MO6Ths", name: "Full playthrough", note: FULL + " In 4K, with the animated scenes, by Shirrako." },
          { key: "told", id: "_kIcWXcjpZs", name: "Told in 2 hours", note: "Not the game itself: The Exploring Series tells the whole story over footage, in two hours and twenty minutes. A good choice if nine hours is too many." }
        ] },
      { key: "ova", title: "Time and Space Adventures", year: 1996, rank: 2, show: "anime short",
        blurb: "A fifteen-minute comedy cartoon made for a festival, starring two of the game's monsters. A curiosity, not story.",
        links: [yt("Search YouTube for it", "Chrono Trigger OVA Nuumamonja Time and Space Adventures")] },
      { key: "cc", title: "Chrono Cross", year: 1999, rank: 3, kind: "main",
        blurb: "A different hero in a different place, twenty years later. Its links to Chrono Trigger come late and are worth waiting for.",
        versions: [{ key: "movie", id: "oUZpeVXyyRo", name: "Movie cut", note: "A movie cut of the 2022 remaster, by BuffMaister." }] }
    ]
  }
];
