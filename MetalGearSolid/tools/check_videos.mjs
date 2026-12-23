// Are all videos still on YouTube and allowed to play on other sites?   node tools/check_videos.mjs
import { VIDEOS } from "../src/videos.gen.js";
const ids = Object.keys(VIDEOS), bad = [];
async function check(id) {
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const r = await fetch("https://www.youtube.com/oembed?format=json&url=" + encodeURIComponent("https://www.youtube.com/watch?v=" + id), { signal: AbortSignal.timeout(10000) });
      if (r.ok) return;
      if (r.status < 500 && r.status !== 429) { bad.push(id + " (" + r.status + ")"); return; }
    } catch { /* try again */ }
    await new Promise((done) => setTimeout(done, 1500));
  }
  bad.push(id + " (no answer)");
}
for (let i = 0; i < ids.length; i += 7) await Promise.all(ids.slice(i, i + 7).map(check));
console.log(bad.length ? "Not available: " + bad.join(", ") : `All ${ids.length} videos are available.`);
process.exit(bad.length ? 1 : 0);
