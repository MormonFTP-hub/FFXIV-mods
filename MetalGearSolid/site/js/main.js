import { route, wire } from "./ui.js";
import { start } from "./sync.js";
wire();
route();
start();
document.getElementById("starting")?.remove();
