// Draws the share picture and the app icons from the site's own artwork, using the installed Chrome.
//   node tools/make_images.mjs
import { spawnSync } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { COLOURS, art } from "../site/js/art.js";

const chrome = ["C:/Program Files/Google/Chrome/Application/chrome.exe", "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"].find(existsSync);
if (!chrome) throw new Error("Chrome or Edge is needed to draw the pictures");
const img = fileURLToPath(new URL("../site/img/", import.meta.url)), work = mkdtempSync(join(tmpdir(), "sw-"));
const icon = readFileSync(join(img, "icon.svg"), "utf8");
const font = `<link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Archivo:wdth,wght@62..125,400..800">`;

function shoot(name, w, h, body) {
  const page = join(work, name + ".html");
  writeFileSync(page, `<!doctype html><meta charset="utf-8">${font}<style>*{margin:0;box-sizing:border-box}body{width:${w}px;height:${h}px;overflow:hidden;background:#121419;color:#f4f3ef;font-family:Archivo}svg{display:block;width:100%;height:100%}</style>${body}`);
  const r = spawnSync(chrome, ["--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1", "--virtual-time-budget=6000", `--user-data-dir=${join(work, "profile")}`, `--window-size=${w},${h}`, `--screenshot=${join(img, name + ".png")}`, pathToFileURL(page).href], { timeout: 45000 });
  if (r.status !== 0) throw new Error(name + ": " + r.stderr);
  console.log(name + ".png");
}
shoot("share", 1200, 630, `<div style="position:absolute;inset:0 0 0 560px;display:grid;grid-template-columns:repeat(4,1fr);grid-template-rows:1fr 1fr 1fr">${Object.keys(COLOURS).concat("mgs").map((k, i) => `<div style="overflow:hidden">${art(k, i > 10 ? "mgs2" : "")}</div>`).join("")}</div>
<div style="position:absolute;left:64px;top:150px;width:460px"><div style="font-size:30px;font-variation-settings:'wdth' 88,'wght' 720">Story Watch</div><div style="margin-top:22px;font-size:60px;line-height:1.02;letter-spacing:-.015em;font-variation-settings:'wdth' 100,'wght' 740">The whole story.<br>No controller.</div></div>`);
for (const size of [180, 512]) shoot("icon-" + size, size, size, icon.replace(' rx="14"', ""));
