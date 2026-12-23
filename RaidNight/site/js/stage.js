// The 3D stage: one WebGL view that shows either a character figure (a .glb from /models) on a lit pedestal, or a
// person's own character as a standing card made from their Lodestone picture and dressed in the theme's frame,
// lettering, emblem and avatar. three.js is loaded only when a stage is first shown. With no model for a slug it
// shows a drifting crystal instead.

let THREE = null, libs = null, manifest = null;

async function load() {
  if (!libs) {
    libs = (async () => {
      THREE = await import('three');
      const [{ GLTFLoader }, { OrbitControls }, { RoomEnvironment }] = await Promise.all([
        import('../vendor/GLTFLoader.js'), import('../vendor/OrbitControls.js'), import('../vendor/RoomEnvironment.js'),
      ]);
      return { GLTFLoader, OrbitControls, RoomEnvironment };
    })();
  }
  return libs;
}
/** The list of figures that were exported for the site (empty when there are none). */
export async function figures() {
  if (!manifest) {
    manifest = fetch('/models/manifest.json').then((r) => (r.ok ? r.json() : [])).then((a) => (Array.isArray(a) ? a : [])).catch(() => []);
  }
  return manifest;
}
const picture = async (url) => { const img = new Image(); img.src = url; await img.decode(); return img; };
const rgba = (hex, a) => { const n = parseInt(hex.replace('#', ''), 16); return `rgba(${(n >> 16) & 255},${(n >> 8) & 255},${n & 255},${a})`; };

export class Stage {
  constructor() {
    this.host = null; this.slug = undefined; this.ready = false; this.visible = true; this.token = 0;
    this.rim = '#6cb6ff';
  }

  /**
   * Put the stage's canvas inside `host` (it moves there if it was somewhere else) and show `what`:
   * a figure's slug, or { src, name, sub, fallback, look, glb } for a person's own character: `glb` is the address
   * of their built 3D model when there is one; otherwise (or if it fails to load) the card is shown (see makeCard).
   */
  async mount(host, what, rim) {
    this.host = host;
    if (rim) this.rim = rim;
    const slug = typeof what === 'string' || !what ? what
      : what.glb ? `glb:${what.glb}` : `card:${what.src}|${what.name}|${what.sub}|${what.look.id}|${what.look.frame}`;
    if (this.el) host.append(this.el);
    host.classList.toggle('loading', !this.ready || slug !== this.slug);
    try {
      await this.init();
    } catch (e) {
      host.classList.remove('loading'); host.classList.add('no3d');      // no WebGL: the CSS backdrop stays
      return;
    }
    if (this.host !== host) return;
    host.append(this.el);
    this.observe();
    this.resize();
    this.setRim(this.rim);
    if (slug !== this.slug) await this.show(slug, what);
    host.classList.remove('loading');
  }

  async init() {
    if (this.ready) return;
    if (this.initing) return this.initing;
    this.initing = (async () => {
      const { OrbitControls, RoomEnvironment } = await load();
      const r = this.renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, powerPreference: 'low-power' });
      r.setPixelRatio(Math.min(2, devicePixelRatio || 1));
      r.outputColorSpace = THREE.SRGBColorSpace;
      r.toneMapping = THREE.ACESFilmicToneMapping;
      r.toneMappingExposure = 1.05;
      this.el = r.domElement;
      this.el.className = 'stage-canvas';
      this.scene = new THREE.Scene();
      const pm = new THREE.PMREMGenerator(r);
      this.scene.environment = pm.fromScene(new RoomEnvironment(), 0.04).texture;
      this.scene.environmentIntensity = 0.55;
      this.camera = new THREE.PerspectiveCamera(28, 1, 0.05, 60);
      this.camera.position.set(0.6, 1.25, 4.6);

      this.hemi = new THREE.HemisphereLight(0xffffff, 0x202028, 0.7);
      this.key = new THREE.DirectionalLight(0xfff4e6, 2.3); this.key.position.set(2.2, 3.4, 3.2);
      this.rimL = new THREE.DirectionalLight(0x6cb6ff, 3.2); this.rimL.position.set(-2.6, 2.4, -3.2);
      this.fill = new THREE.DirectionalLight(0x6cb6ff, 0.55); this.fill.position.set(-3, 0.8, 2);
      this.scene.add(this.hemi, this.key, this.rimL, this.fill);

      // Pedestal: a soft contact shadow and a glowing ring.
      const sc = document.createElement('canvas'); sc.width = sc.height = 128;
      const g = sc.getContext('2d'), grd = g.createRadialGradient(64, 64, 4, 64, 64, 62);
      grd.addColorStop(0, 'rgba(0,0,0,.62)'); grd.addColorStop(0.55, 'rgba(0,0,0,.25)'); grd.addColorStop(1, 'rgba(0,0,0,0)');
      g.fillStyle = grd; g.fillRect(0, 0, 128, 128);
      const shadow = new THREE.Mesh(new THREE.PlaneGeometry(1.9, 1.9), new THREE.MeshBasicMaterial({ map: new THREE.CanvasTexture(sc), transparent: true, depthWrite: false }));
      shadow.rotation.x = -Math.PI / 2; shadow.position.y = 0.002;
      this.ring = new THREE.Mesh(new THREE.RingGeometry(0.78, 0.8, 96), new THREE.MeshBasicMaterial({ color: 0x6cb6ff, transparent: true, opacity: 0.75, side: THREE.DoubleSide, depthWrite: false, blending: THREE.AdditiveBlending }));
      this.ring.rotation.x = -Math.PI / 2; this.ring.position.y = 0.004;
      this.ring2 = new THREE.Mesh(new THREE.RingGeometry(0.93, 0.936, 96), this.ring.material.clone());
      this.ring2.material.opacity = 0.35; this.ring2.rotation.x = -Math.PI / 2; this.ring2.position.y = 0.004;
      this.scene.add(shadow, this.ring, this.ring2);

      this.root = new THREE.Group(); this.scene.add(this.root);
      const c = this.controls = new OrbitControls(this.camera, this.el);
      c.enablePan = false; c.enableDamping = true; c.dampingFactor = 0.08;
      c.minPolarAngle = Math.PI * 0.22; c.maxPolarAngle = Math.PI * 0.56;
      // A figure turns all the way round; a card only sways, so its face stays in view.
      this.still = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
      c.autoRotate = !this.still(); c.autoRotateSpeed = 0.9;
      c.addEventListener('start', () => { c.autoRotate = false; this.held = true; clearTimeout(this.resume); });
      c.addEventListener('end', () => { this.resume = setTimeout(() => { this.held = false; c.autoRotate = !this.still() && !this.card; }, 6000); });
      this.clock = new THREE.Clock();
      this.ro = new ResizeObserver(() => this.resize());
      this.io = new IntersectionObserver((es) => { this.visible = es[es.length - 1].isIntersecting; this.kick(); });
      document.addEventListener('visibilitychange', () => this.kick());
      this.ready = true;
    })();
    return this.initing;
  }

  observe() {
    this.ro.disconnect(); this.io.disconnect();
    if (this.host) { this.ro.observe(this.host); this.io.observe(this.host); }
  }
  resize() {
    if (!this.ready || !this.host) return;
    const w = this.host.clientWidth || 300, h = this.host.clientHeight || 400;
    this.renderer.setSize(w, h, false);
    this.camera.aspect = w / h;
    this.frame();
    this.camera.updateProjectionMatrix();
    this.kick();
  }
  setRim(color) {
    this.rim = color;
    if (!this.ready) return;
    this.rimL.color.set(color); this.fill.color.set(color);
    this.ring.material.color.set(color); this.ring2.material.color.set(color);
    if (this.crystalMat) { this.crystalMat.color.set(color); this.crystalMat.emissive.set(color); }
    this.kick();
  }

  /** Aim the camera so a figure of height `this.h` fills the view, whatever the stage's shape. */
  frame() {
    const h = this.h || 1.7, a = this.camera.aspect || 1;
    const target = h * 0.52;
    const fov = (this.camera.fov * Math.PI) / 180;
    let dist = (h * 0.62) / Math.tan(fov / 2);
    if (a < 0.62) dist *= 0.62 / a;                         // narrow stage: step back so shoulders fit
    const dir = this.camera.position.clone().sub(this.controls.target).normalize();
    if (!this.framed) dir.set(0.14, 0.1, 1).normalize();
    this.controls.target.set(0, target, 0);
    this.camera.position.copy(this.controls.target).addScaledVector(dir, dist);
    this.controls.minDistance = dist * 0.45; this.controls.maxDistance = dist * 1.5;
    this.framed = true;
  }

  clear() {
    if (this.mixer) { this.mixer.stopAllAction(); this.mixer = null; }
    for (const o of [...this.root.children]) {
      this.root.remove(o);
      o.traverse((n) => {
        if (n.geometry) n.geometry.dispose();
        for (const m of [].concat(n.material || [])) { for (const v of Object.values(m)) if (v && v.isTexture) v.dispose(); m.dispose(); }
      });
    }
    this.crystalMat = null; this.spin = null; this.card = null;
  }
  placed(h) {
    this.h = h;
    const s = Math.max(0.75, Math.min(1.6, h / 1.7));
    this.ring.scale.setScalar(s); this.ring2.scale.setScalar(s);
    this.framed = false; this.frame();
    if (this.host) this.host.classList.remove('loading');
    this.kick();
  }

  async show(slug, what) {
    const my = ++this.token;
    this.slug = slug;
    if (this.host) this.host.classList.add('loading');
    let own = null;
    if (what && typeof what === 'object' && what.glb) {
      try {
        const { GLTFLoader } = await load();
        own = await new GLTFLoader().loadAsync(what.glb);
      } catch (e) { console.warn('character model failed to load', what.glb, e); }
      if (my !== this.token) return;
    }
    if (what && typeof what === 'object' && !own) {
      const card = what.src ? await this.makeCard(what).catch((e) => { console.warn('character card failed', e); return null; }) : null;
      if (my !== this.token) return;
      if (card) {
        this.clear();
        this.root.add(card);
        this.card = card; this.cardT0 = this.clock.elapsedTime;
        this.controls.autoRotate = false;
        this.placed(1.82);
        return;
      }
      slug = what.fallback;                                    // the picture would not load: the theme's figure after all
    }
    this.controls.autoRotate = !this.still() && !this.held;
    const list = own ? [] : await figures();
    const entry = list.find((f) => f.slug === slug);
    let obj = own ? own.scene : null, clips = own ? own.animations || [] : [];
    if (entry) {
      try {
        const { GLTFLoader } = await load();
        const gltf = await new GLTFLoader().loadAsync('/models/' + entry.file);
        obj = gltf.scene; clips = gltf.animations || [];
      } catch (e) { console.warn('figure failed to load', slug, e); }
    }
    if (my !== this.token) return;
    this.clear();
    if (obj) {
      obj.traverse((n) => {
        if (!n.isMesh) return;
        n.frustumCulled = false;                               // skinned bounds are unreliable
        for (const m of [].concat(n.material)) { if (m.map) m.map.anisotropy = 4; if (m.transparent) m.depthWrite = m.alphaTest > 0; }
      });
      // Stand it on the pedestal, centred, and measure it.
      const box = new THREE.Box3().setFromObject(obj), size = box.getSize(new THREE.Vector3()), mid = box.getCenter(new THREE.Vector3());
      const k = size.y > 4 || size.y < 0.4 ? 1.7 / size.y : 1;  // a model in odd units is brought to human height
      obj.scale.multiplyScalar(k);
      obj.position.set(-mid.x * k, -box.min.y * k, -mid.z * k);
      this.root.add(obj);
      if (clips.length) { this.mixer = new THREE.AnimationMixer(obj); this.mixer.clipAction(clips[0]).play(); }
      this.placed(size.y * k);
    } else {
      this.root.add(this.crystal());
      this.placed(1.7);
    }
  }

  /**
   * A person's own character as a card standing on the pedestal: their Lodestone picture, with the name plate, frame,
   * emblem and avatar of the theme. `look` = { id, frame, bg, ink, fontD, fontB, upper, shape, emblem: [path, paint],
   * themeName, poster }.
   */
  async makeCard({ src, name, sub, look }) {
    const [img, mascot] = await Promise.all([
      picture('/api/portrait?u=' + encodeURIComponent(src)),
      look.poster ? picture(look.poster).catch(() => null) : null,
      Promise.all([document.fonts.load(`700 46px ${look.fontD}`), document.fonts.load(`600 24px ${look.fontB}`)]).catch(() => {}),
    ]);
    const W = 640, H = 900, { frame: fc, bg, shape } = look;
    const R = { round: 34, sticker: 46, window: 14, pixel: 6, paper: 8, square: 3, cut: 0 }[shape] ?? 30;
    // The card's outline, pulled in by `i` pixels.
    const outline = (g, i) => {
      g.beginPath();
      if (shape === 'cut') { const c = 44; g.moveTo(c + i, i); g.lineTo(W - i, i); g.lineTo(W - i, H - c - i); g.lineTo(W - c - i, H - i); g.lineTo(i, H - i); g.lineTo(i, c + i); g.closePath(); }
      else g.roundRect(i, i, W - i * 2, H - i * 2, Math.max(0, R - i / 2));
    };
    const stroke = (g, i, width, color) => { g.lineWidth = width; g.strokeStyle = color; outline(g, i + width / 2); g.stroke(); };
    const framing = (g) => {
      if (shape === 'window') { stroke(g, 0, 9, '#e6ecfb'); stroke(g, 9, 4, '#0a1550'); }
      else if (shape === 'pixel') { stroke(g, 0, 14, '#6a3d1c'); stroke(g, 14, 7, '#d9a35a'); stroke(g, 21, 3, '#6a3d1c'); }
      else if (shape === 'paper') { stroke(g, 0, 5, fc); stroke(g, 14, 1.5, fc); }
      else if (shape === 'sticker') { stroke(g, 0, 14, '#ffffff'); stroke(g, 12, 6, fc); }
      else if (shape === 'square') { stroke(g, 0, 3, fc); stroke(g, 12, 1, rgba('#ffffff', 0.35)); }
      else { stroke(g, 0, 9, fc); stroke(g, 15, 2, 'rgba(255,255,255,.5)'); }
    };
    const emblem = (g, x, y, size, color) => {
      const [d, paint] = look.emblem, p = new Path2D(d);
      g.save(); g.translate(x - size / 2, y - size / 2); g.scale(size / 24, size / 24);
      g.fillStyle = g.strokeStyle = color; g.lineWidth = 1.8; g.lineJoin = g.lineCap = 'round';
      if (paint === 'fill') g.fill(p); else if (paint === 'evenodd') g.fill(p, 'evenodd'); else if (paint === 'stroke') g.stroke(p);
      else { g.globalAlpha = 0.35; g.fill(p); g.globalAlpha = 1; g.stroke(p); }
      g.restore();
    };
    const canvas = (draw) => {
      const c = document.createElement('canvas'); c.width = W; c.height = H;
      const g = c.getContext('2d'); outline(g, 0); g.clip(); draw(g);
      const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8;
      return t;
    };
    const cased = (s) => (look.upper ? s.toUpperCase() : s);

    const front = canvas((g) => {
      const k = Math.max(W / img.naturalWidth, H / img.naturalHeight), w = img.naturalWidth * k, h = img.naturalHeight * k;
      g.drawImage(img, (W - w) / 2, (H - h) * 0.3, w, h);
      // Name plate: the picture fades into the theme's own dark.
      const shade = g.createLinearGradient(0, H * 0.56, 0, H);
      shade.addColorStop(0, rgba(bg, 0)); shade.addColorStop(0.5, rgba(bg, 0.8)); shade.addColorStop(1, rgba(bg, 0.97));
      g.fillStyle = shade; g.fillRect(0, H * 0.56, W, H * 0.44);
      // The theme's avatar stands at the corner of the plate, so the character and the theme share the card.
      let room = W - 84, tx = W / 2;
      if (mascot) {
        const mh = 330, mw = mh * (mascot.naturalWidth / mascot.naturalHeight);
        g.save(); g.shadowColor = rgba(bg, 0.9); g.shadowBlur = 22;
        g.drawImage(mascot, W - mw + 18, H - mh - 10, mw, mh);
        g.restore();
        room = W - mw - 40; tx = 44; g.textAlign = 'left';
      } else g.textAlign = 'center';
      g.fillStyle = look.ink; g.shadowColor = rgba(bg, 0.95); g.shadowBlur = 14;
      let size = 52; const label = cased(name);
      g.font = `700 ${size}px ${look.fontD}`;
      while (g.measureText(label).width > room && size > 24) { size -= 2; g.font = `700 ${size}px ${look.fontD}`; }
      g.fillText(label, tx, H - 84);
      if (sub) { g.font = `600 24px ${look.fontB}`; g.fillStyle = fc; g.fillText(sub.toUpperCase(), tx, H - 46); }
      g.shadowBlur = 0;
      // Emblem badge in the corner.
      const ex = shape === 'cut' ? 96 : 78, ey = 80;
      g.beginPath(); g.arc(ex, ey, 44, 0, 6.2832); g.fillStyle = rgba(bg, 0.86); g.fill(); g.lineWidth = 3; g.strokeStyle = fc; g.stroke();
      emblem(g, ex, ey, 52, fc);
      framing(g);
    });
    const back = canvas((g) => {
      g.fillStyle = bg; g.fillRect(0, 0, W, H);
      const glow = g.createRadialGradient(W / 2, H * 0.4, 10, W / 2, H * 0.4, 380); glow.addColorStop(0, rgba(this.rim, 0.55)); glow.addColorStop(1, rgba(this.rim, 0));
      g.fillStyle = glow; g.fillRect(0, 0, W, H);
      emblem(g, W / 2, H * 0.4, 300, fc);
      g.textAlign = 'center'; g.fillStyle = look.ink; g.font = `700 50px ${look.fontD}`; g.fillText(cased('Raid Night'), W / 2, H - 150);
      g.font = `600 24px ${look.fontB}`; g.fillStyle = fc; g.fillText(look.themeName.toUpperCase(), W / 2, H - 108);
      framing(g);
    });

    const card = new THREE.Group();
    const w = 1.1, h = w * (H / W), geo = new THREE.PlaneGeometry(w, h);
    const face = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: front, transparent: true, toneMapped: false }));
    const rear = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: back, transparent: true, toneMapped: false }));
    face.position.z = 0.004; rear.position.z = -0.004; rear.rotation.y = Math.PI;
    // A soft halo behind it in the theme's light.
    const hc = document.createElement('canvas'); hc.width = hc.height = 128;
    const hg = hc.getContext('2d'), grd = hg.createRadialGradient(64, 64, 8, 64, 64, 64);
    grd.addColorStop(0, this.rim); grd.addColorStop(1, rgba(this.rim, 0)); hg.fillStyle = grd; hg.fillRect(0, 0, 128, 128);
    const halo = new THREE.Sprite(new THREE.SpriteMaterial({ map: new THREE.CanvasTexture(hc), transparent: true, opacity: 0.42, depthWrite: false, blending: THREE.AdditiveBlending }));
    halo.scale.set(w * 2.2, h * 1.45, 1); halo.position.z = -0.06; halo.renderOrder = -1;
    const inner = new THREE.Group(); inner.add(halo, face, rear); inner.position.y = 0.2 + h / 2;
    card.add(inner);
    card.userData = { inner, y: inner.position.y };
    return card;
  }

  /** The stand-in figure: a cluster of crystals that bobs and turns. */
  crystal() {
    const g = new THREE.Group();
    const mat = this.crystalMat = new THREE.MeshPhysicalMaterial({
      color: this.rim, emissive: this.rim, emissiveIntensity: 0.35, roughness: 0.12, metalness: 0.1, flatShading: true,
      transparent: true, opacity: 0.92, clearcoat: 1, clearcoatRoughness: 0.1,
    });
    const shard = (r, len, x, y, z, tilt, turn) => {
      const pts = [new THREE.Vector2(0, -len / 2), new THREE.Vector2(r, -len * 0.3), new THREE.Vector2(r * 0.92, len * 0.28), new THREE.Vector2(0, len / 2)];
      const m = new THREE.Mesh(new THREE.LatheGeometry(pts, 6), mat);
      m.position.set(x, y, z); m.rotation.set(tilt, turn, tilt * 0.6);
      return m;
    };
    g.add(shard(0.2, 1.15, 0, 1.0, 0, 0, 0), shard(0.1, 0.56, 0.36, 0.7, 0.06, 0.35, 1), shard(0.085, 0.46, -0.33, 0.78, -0.08, -0.4, 2), shard(0.06, 0.32, 0.12, 0.42, 0.3, 0.6, 3));
    const n = 70, pos = new Float32Array(n * 3);
    for (let i = 0; i < n; i++) { const a = Math.random() * 6.283, rr = 0.45 + Math.random() * 0.5; pos.set([Math.cos(a) * rr, 0.25 + Math.random() * 1.5, Math.sin(a) * rr], i * 3); }
    const pg = new THREE.BufferGeometry(); pg.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    const pts = new THREE.Points(pg, new THREE.PointsMaterial({ color: 0xffffff, size: 0.022, transparent: true, opacity: 0.8, depthWrite: false, blending: THREE.AdditiveBlending }));
    g.add(pts);
    this.spin = { g, pts };
    return g;
  }

  kick() { if (!this.raf && this.ready && this.visible && !document.hidden && this.host && this.host.isConnected) this.raf = requestAnimationFrame(() => this.tick()); }
  tick() {
    this.raf = 0;
    if (!this.visible || document.hidden || !this.host || !this.host.isConnected) return;
    const dt = Math.min(0.05, this.clock.getDelta()), t = this.clock.elapsedTime;
    if (this.mixer) this.mixer.update(dt);
    if (this.spin) { this.spin.g.position.y = Math.sin(t * 1.1) * 0.05; this.spin.pts.rotation.y = t * 0.25; }
    if (this.card) {
      // It turns in from its back, then sways and floats a little.
      const still = this.still(), p = still ? 1 : Math.min(1, (t - this.cardT0) / 1.1), e = 1 - (1 - p) ** 3;
      this.card.rotation.y = (1 - e) * Math.PI + (still ? 0 : Math.sin((t - this.cardT0) * 0.7) * 0.4 * e);
      this.card.scale.setScalar(0.7 + 0.3 * e);
      this.card.userData.inner.position.y = this.card.userData.y + (still ? 0 : Math.sin(t * 1.2) * 0.025);
    }
    this.ring.material.opacity = 0.55 + 0.25 * Math.sin(t * 1.6);
    this.ring2.rotation.z = t * 0.12;
    this.controls.update();
    this.renderer.render(this.scene, this.camera);
    this.raf = requestAnimationFrame(() => this.tick());
  }
}
