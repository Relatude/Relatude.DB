// The video player of Relatude.DB.Web: makes a player of every <relatude-video src="…"> on the page, with subtitles
// and qualities to choose. Plain JavaScript, no dependencies; served by the site at {path}/video.js.
(() => {
  'use strict';
  if (window.customElements == null || customElements.get('relatude-video')) return;

  const me = document.currentScript;
  const base = me && me.src ? new URL('.', me.src).pathname.replace(/\/$/, '') : '/relatude.web';
  const QUALITY_KEY = 'relatude.video.quality';
  const SUBTITLES_KEY = 'relatude.video.subtitles';
  const VOICE_KEY = 'relatude.video.voice';
  const IDLE_AFTER = 2500;

  const WORDS = {
    en: { play: 'Play', pause: 'Pause', mute: 'Mute', unmute: 'Unmute', volume: 'Volume', seek: 'Seek', subtitles: 'Subtitles', voice: 'Audio language', off: 'Off', quality: 'Quality', auto: 'Auto', original: 'Original', fullscreen: 'Full screen', exitFullscreen: 'Exit full screen', preparing: 'Preparing…', failed: 'Could not be made', player: 'Video player' },
    nb: { play: 'Spill av', pause: 'Pause', mute: 'Lyd av', unmute: 'Lyd på', volume: 'Volum', seek: 'Spol', subtitles: 'Undertekster', voice: 'Lydspråk', off: 'Av', quality: 'Kvalitet', auto: 'Automatisk', original: 'Original', fullscreen: 'Fullskjerm', exitFullscreen: 'Avslutt fullskjerm', preparing: 'Forbereder…', failed: 'Kunne ikke lages', player: 'Videospiller' },
    sv: { play: 'Spela', pause: 'Pausa', mute: 'Ljud av', unmute: 'Ljud på', volume: 'Volym', seek: 'Spola', subtitles: 'Undertexter', voice: 'Ljudspråk', off: 'Av', quality: 'Kvalitet', auto: 'Automatisk', original: 'Original', fullscreen: 'Helskärm', exitFullscreen: 'Avsluta helskärm', preparing: 'Förbereder…', failed: 'Kunde inte skapas', player: 'Videospelare' },
    da: { play: 'Afspil', pause: 'Pause', mute: 'Lyd fra', unmute: 'Lyd til', volume: 'Lydstyrke', seek: 'Spol', subtitles: 'Undertekster', voice: 'Lydsprog', off: 'Fra', quality: 'Kvalitet', auto: 'Automatisk', original: 'Original', fullscreen: 'Fuld skærm', exitFullscreen: 'Afslut fuld skærm', preparing: 'Forbereder…', failed: 'Kunne ikke laves', player: 'Videoafspiller' },
    de: { play: 'Abspielen', pause: 'Pause', mute: 'Stumm', unmute: 'Ton an', volume: 'Lautstärke', seek: 'Spulen', subtitles: 'Untertitel', voice: 'Audiosprache', off: 'Aus', quality: 'Qualität', auto: 'Automatisch', original: 'Original', fullscreen: 'Vollbild', exitFullscreen: 'Vollbild beenden', preparing: 'Wird vorbereitet…', failed: 'Konnte nicht erstellt werden', player: 'Videoplayer' },
    fr: { play: 'Lire', pause: 'Pause', mute: 'Couper le son', unmute: 'Activer le son', volume: 'Volume', seek: 'Avancer', subtitles: 'Sous-titres', voice: 'Langue audio', off: 'Désactivés', quality: 'Qualité', auto: 'Automatique', original: 'Originale', fullscreen: 'Plein écran', exitFullscreen: 'Quitter le plein écran', preparing: 'Préparation…', failed: 'Impossible à créer', player: 'Lecteur vidéo' },
    es: { play: 'Reproducir', pause: 'Pausa', mute: 'Silenciar', unmute: 'Activar sonido', volume: 'Volumen', seek: 'Buscar', subtitles: 'Subtítulos', voice: 'Idioma del audio', off: 'Desactivados', quality: 'Calidad', auto: 'Automática', original: 'Original', fullscreen: 'Pantalla completa', exitFullscreen: 'Salir de pantalla completa', preparing: 'Preparando…', failed: 'No se pudo crear', player: 'Reproductor de vídeo' },
  };
  WORDS.no = WORDS.nn = WORDS.nb;
  const pageLanguage = () => (document.documentElement.lang || 'en').toLowerCase().split('-')[0];
  const words = () => WORDS[pageLanguage()] || WORDS.en;

  // the pure parts ///////////////////////////////////////////////////////////////////////////////////////////////

  /** "01:02:03.500" or "02:03.500" (or with a comma) in seconds; NaN when it is no time. */
  function parseTime(text) {
    const m = /^(?:(\d+):)?(\d{1,2}):(\d{1,2})(?:[.,](\d{1,3}))?$/.exec(text.trim());
    if (!m) return NaN;
    return (+(m[1] || 0)) * 3600 + (+m[2]) * 60 + (+m[3]) + (m[4] ? +m[4].padEnd(3, '0') / 1000 : 0);
  }

  /** The cues of a WebVTT file: [{ start, end, text }], tags taken out of the text, in the order given. */
  function parseVtt(text) {
    const cues = [];
    const blocks = String(text || '').replace(/\r\n?/g, '\n').split(/\n{2,}/);
    for (const block of blocks) {
      const lines = block.split('\n');
      const at = lines.findIndex(l => l.includes('-->'));
      if (at < 0) continue;
      const [from, rest] = lines[at].split('-->');
      const start = parseTime(from), end = parseTime((rest || '').trim().split(/\s+/)[0] || '');
      if (isNaN(start) || isNaN(end)) continue;
      const said = lines.slice(at + 1).join('\n').replace(/<[^>]*>/g, '').trim();
      if (said) cues.push({ start, end, text: said });
    }
    return cues;
  }

  /** The text of the cues shown at a time. */
  function cueText(cues, time) {
    return cues.filter(c => time >= c.start && time < c.end).map(c => c.text).join('\n');
  }

  /** The best quality made that is not higher than the height asked for; null for the original. */
  function chooseQuality(qualities, height) {
    let best = null;
    for (const q of qualities || []) {
      if (!q.ready || q.height > height) continue;
      if (!best || q.height > best.height) best = q;
    }
    return best;
  }

  /**
   * The frames of an animated WebP, as the server makes a video's for scrubbing: each frame the whole picture, shown
   * until the next one's time. A browser shows such a file as an animation and gives no frame of it alone, so the RIFF
   * container is taken apart: [{ time, still }], the time in seconds and the frame as a still WebP file's bytes.
   * A still WebP is one frame at 0; anything else gives none.
   */
  function readFrames(bytes) {
    const tag = at => String.fromCharCode(bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]);
    const u24 = (b, at) => b[at] | (b[at + 1] << 8) | (b[at + 2] << 16);
    const u32 = (b, at) => (b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24)) >>> 0;
    if (!bytes || bytes.length < 12 || tag(0) !== 'RIFF' || tag(8) !== 'WEBP') return [];
    const chunks = (b, from, to) => {
      const list = [];
      for (let at = from; at + 8 <= to;) {
        const size = u32(b, at + 4), end = at + 8 + size;
        if (end > to) break; // cut short: what came whole is kept
        list.push({ kind: String.fromCharCode(b[at], b[at + 1], b[at + 2], b[at + 3]), data: b.subarray(at + 8, end) });
        at = end + (size & 1);
      }
      return list;
    };
    const file = parts => {
      const length = parts.reduce((sum, c) => sum + 8 + c.data.length + (c.data.length & 1), 4);
      const out = new Uint8Array(8 + length), view = new DataView(out.buffer);
      const put = (at, text) => { for (let i = 0; i < 4; i++) out[at + i] = text.charCodeAt(i); };
      put(0, 'RIFF'); view.setUint32(4, length, true); put(8, 'WEBP');
      let at = 12;
      for (const c of parts) {
        put(at, c.kind); view.setUint32(at + 4, c.data.length, true); out.set(c.data, at + 8);
        at += 8 + c.data.length + (c.data.length & 1);
      }
      return out;
    };
    const frames = [];
    let at = 0;
    for (const chunk of chunks(bytes, 12, Math.min(bytes.length, 8 + u32(bytes, 4)))) {
      if (chunk.kind !== 'ANMF' || chunk.data.length < 16) continue;
      const picture = chunks(chunk.data, 16, chunk.data.length).find(c => c.kind === 'VP8 ' || c.kind === 'VP8L');
      if (picture) frames.push({ time: at / 1000, still: file([picture]) });
      at += u24(chunk.data, 12);
    }
    return frames.length ? frames : [{ time: 0, still: bytes }];
  }

  /** The frame shown at a time: the last that starts at or before it, else the first; null of none. */
  function frameAt(frames, time) {
    if (!frames || !frames.length) return null;
    let low = 0, high = frames.length - 1;
    while (low < high) {
      const mid = (low + high + 1) >> 1;
      if (frames[mid].time <= time) low = mid; else high = mid - 1;
    }
    return frames[low];
  }

  /**
   * Keeps a sound with the video it is heard in place of: plays, pauses, seeks and goes at its speed. `sounding` is told
   * once the sound can be heard, so the video is silenced only then, and when it no longer can. Returns what ends it.
   */
  function followVideo(video, sound, sounding) {
    const near = 0.06, far = 0.35;
    let heard = false;
    const tell = on => { if (heard !== on) sounding(heard = on); };
    const play = () => {
      if (video.paused || video.ended || video.seeking || sound.readyState < 3) return;
      if (Math.abs(sound.currentTime - video.currentTime) > near) sound.currentTime = video.currentTime;
      sound.playbackRate = video.playbackRate;
      tell(true);
      Promise.resolve(sound.play()).catch(e => { if (!e || e.name !== 'AbortError') tell(false); });
    };
    const pause = () => sound.pause();
    // a small drift is made up for by the speed, a large one by a jump
    const keepUp = () => {
      if (sound.paused || video.paused || video.seeking) return;
      const ahead = sound.currentTime - video.currentTime, off = Math.abs(ahead);
      if (off > far) sound.currentTime = video.currentTime;
      sound.playbackRate = video.playbackRate * (off <= near || off > far ? 1 : ahead > 0 ? 0.96 : 1.04);
    };
    const failed = () => { pause(); tell(false); };
    // a sound can play again after every seek too, those made here among them
    const ready = () => { tell(true); if (sound.paused) play(); };
    const all = [
      [video, 'playing', play], [video, 'seeked', play], [video, 'pause', pause], [video, 'waiting', pause], [video, 'seeking', pause],
      [video, 'ended', pause], [video, 'emptied', pause], [video, 'ratechange', keepUp], [sound, 'canplay', ready], [sound, 'error', failed],
    ];
    for (const [on, event, act] of all) on.addEventListener(event, act);
    const timer = setInterval(keepUp, 500);
    if (sound.readyState >= 3) ready();
    return () => {
      for (const [on, event, act] of all) on.removeEventListener(event, act);
      clearInterval(timer);
      pause();
      tell(false);
    };
  }

  /** Seconds as m:ss, or h:mm:ss for an hour and more. */
  function clock(seconds) {
    if (!isFinite(seconds) || seconds < 0) seconds = 0;
    const s = Math.floor(seconds % 60), m = Math.floor(seconds / 60) % 60, h = Math.floor(seconds / 3600);
    const ss = String(s).padStart(2, '0');
    return h > 0 ? h + ':' + String(m).padStart(2, '0') + ':' + ss : m + ':' + ss;
  }

  const stored = key => { try { return localStorage.getItem(key); } catch { return null; } };
  const store = (key, value) => { try { localStorage.setItem(key, value); } catch { /* private mode */ } };

  // the player //////////////////////////////////////////////////////////////////////////////////////////////////

  const ICONS = {
    play: '<path d="M8 5v14l11-7z"/>',
    pause: '<path d="M6 5h4v14H6zm8 0h4v14h-4z"/>',
    volume: '<path d="M3 9v6h4l5 5V4L7 9H3zm13.5 3A4.5 4.5 0 0 0 14 8v8a4.5 4.5 0 0 0 2.5-4zM14 3.2v2.1a7 7 0 0 1 0 13.4v2.1a9 9 0 0 0 0-17.6z"/>',
    muted: '<path d="M3 9v6h4l5 5V4L7 9H3zm13.6 3 2.7-2.7-1.4-1.4-2.7 2.7-2.7-2.7-1.4 1.4 2.7 2.7-2.7 2.7 1.4 1.4 2.7-2.7 2.7 2.7 1.4-1.4z"/>',
    cc: '<path d="M19 4H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2zm-8 7H9.5v-.5h-2v3h2V13H11v1a1 1 0 0 1-1 1H7a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1h3a1 1 0 0 1 1 1zm7 0h-1.5v-.5h-2v3h2V13H18v1a1 1 0 0 1-1 1h-3a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1h3a1 1 0 0 1 1 1z"/>',
    voice: '<path d="M9 11.5a3.75 3.75 0 1 0 0-7.5 3.75 3.75 0 0 0 0 7.5zM9 13.5c-3.9 0-7 2.1-7 4.8V20h14v-1.7c0-2.7-3.1-4.8-7-4.8zM15.2 4.6l-1 1.7a3.6 3.6 0 0 1 0 3l1 1.7a5.7 5.7 0 0 0 0-6.4zM18.6 2.4l-1 1.7a7.7 7.7 0 0 1 0 7.4l1 1.7a9.9 9.9 0 0 0 0-10.8z"/>',
    gear: '<path d="M19.4 13a7.6 7.6 0 0 0 0-2l2.1-1.6-2-3.5-2.5 1a7.3 7.3 0 0 0-1.7-1L15 3.3h-4l-.3 2.6a7.3 7.3 0 0 0-1.7 1l-2.5-1-2 3.5L6.6 11a7.6 7.6 0 0 0 0 2l-2.1 1.6 2 3.5 2.5-1a7.3 7.3 0 0 0 1.7 1l.3 2.6h4l.3-2.6a7.3 7.3 0 0 0 1.7-1l2.5 1 2-3.5zM13 15.5a3.5 3.5 0 1 1 0-7 3.5 3.5 0 0 1 0 7z" transform="translate(-1 0)"/>',
    full: '<path d="M5 5h5v2H7v3H5zm9 0h5v5h-2V7h-3zM5 14h2v3h3v2H5zm12 3v-3h2v5h-5v-2z"/>',
    exit: '<path d="M8 5h2v5H5V8h3zm6 0h2v3h3v2h-5zM5 14h5v5H8v-3H5zm9 0h5v2h-3v3h-2z"/>',
  };
  const icon = name => '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">' + ICONS[name] + '</svg>';

  const STYLE = `
:host{display:block;position:relative;width:100%;aspect-ratio:var(--relatude-video-ratio,16/9);background:#000;color:#fff;
  font:14px/1.3 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;outline:none;overflow:hidden;border-radius:var(--relatude-video-radius,0)}
:host(:focus-visible){box-shadow:0 0 0 3px var(--relatude-video-accent,#3b82f6)}
::slotted(video){display:block;width:100%;height:100%}
.box{position:absolute;inset:0}
video{display:block;width:100%;height:100%;object-fit:contain;background:#000}
.cap{position:absolute;left:50%;transform:translateX(-50%);bottom:56px;max-width:90%;text-align:center;white-space:pre-line;pointer-events:none;
  font-size:clamp(14px,3.4cqw,28px);transition:bottom .2s}
.cap span{background:rgba(0,0,0,.75);padding:.1em .4em;border-radius:3px;box-decoration-break:clone;-webkit-box-decoration-break:clone}
.box.idle .cap{bottom:16px}
.big{position:absolute;inset:0;margin:auto;width:72px;height:72px;border-radius:50%;border:0;background:var(--relatude-video-bar,rgba(17,17,17,.72));
  color:#fff;cursor:pointer;display:grid;place-items:center}
.big svg{width:40px;height:40px}
.box.playing .big,.box.started.playing .big{display:none}
.bar{position:absolute;left:0;right:0;bottom:0;display:flex;align-items:center;gap:4px;padding:6px 8px;
  background:var(--relatude-video-bar,rgba(17,17,17,.72));transition:opacity .25s}
.box.idle .bar{opacity:0;pointer-events:none}
.box.idle{cursor:none}
button{appearance:none;border:0;background:none;color:inherit;font:inherit;padding:0;cursor:pointer}
.bar button{width:32px;height:32px;display:grid;place-items:center;border-radius:4px;flex:none}
.bar button svg{width:22px;height:22px;fill:currentColor}
.big svg{fill:currentColor}
button:focus-visible,input:focus-visible,.scrub:focus-visible{outline:2px solid var(--relatude-video-accent,#3b82f6);outline-offset:1px}
.bar button:hover{background:rgba(255,255,255,.15)}
.bar button.on{color:var(--relatude-video-accent,#3b82f6)}
.scrub{position:relative;flex:1;height:24px;cursor:pointer;touch-action:none;min-width:40px}
.scrub>div{position:absolute;left:0;top:10px;height:4px;border-radius:2px}
.track{right:0;background:rgba(255,255,255,.25)}
.buf{background:rgba(255,255,255,.45);width:0}
.done{background:var(--relatude-video-accent,#3b82f6);width:0}
.knob{width:12px!important;height:12px!important;top:6px!important;margin-left:-6px;border-radius:50%!important;background:#fff}
.still{position:absolute;inset:0;width:100%;height:100%;object-fit:contain;background:#000;pointer-events:none}
.still[hidden],.tip[hidden]{display:none}
.scrub>.tip{top:auto;bottom:28px;height:auto;left:0;transform:translateX(-50%);padding:3px;border-radius:5px;background:rgba(17,17,17,.94);
  box-shadow:0 2px 10px rgba(0,0,0,.5);text-align:center;font-size:12px;font-variant-numeric:tabular-nums;pointer-events:none;white-space:nowrap}
.tip img{display:block;width:160px;max-width:40cqw;height:auto;border-radius:3px;margin-bottom:2px}
.tip img[hidden]{display:none}
.time{font-variant-numeric:tabular-nums;white-space:nowrap;padding:0 4px;font-size:12px}
input[type=range]{width:70px;accent-color:var(--relatude-video-accent,#3b82f6)}
.menu{position:absolute;right:8px;bottom:48px;min-width:170px;max-height:calc(100% - 60px);overflow:auto;background:rgba(17,17,17,.94);
  border-radius:6px;padding:4px 0;box-shadow:0 4px 18px rgba(0,0,0,.5)}
.menu[hidden]{display:none}
.menu h3{margin:4px 12px 4px;font-size:12px;font-weight:600;opacity:.7}
.menu button{display:flex;width:100%;gap:8px;padding:7px 12px;text-align:left;align-items:baseline}
.menu button:hover,.menu button:focus-visible{background:rgba(255,255,255,.12);outline:none}
.menu button[aria-checked=true]::before{content:"✓";width:1em}
.menu button[aria-checked=false]::before{content:"";width:1em}
.menu small{opacity:.7;margin-left:auto}
@container (max-width:420px){.time,input[type=range]{display:none}}
.box{container-type:inline-size}
`;

  class RelatudeVideo extends HTMLElement {
    connectedCallback() {
      if (this._root) return;
      this._root = this.attachShadow({ mode: 'open' });
      this._root.innerHTML = '<style>' + STYLE + '</style><slot></slot>';
      const width = parseInt(this.getAttribute('width') || '', 10);
      if (width > 0) this.style.maxWidth = width + 'px';
      if (!this.hasAttribute('tabindex')) this.tabIndex = 0;
      const src = this.getAttribute('src');
      if (!src) return;
      fetch(base + '/video?src=' + encodeURIComponent(src), { headers: { Accept: 'application/json' }, credentials: 'same-origin' })
        .then(r => r.ok ? r.json() : Promise.reject(new Error(r.status)))
        .then(data => this._build(data))
        .catch(() => { /* the fallback <video> stays and plays the file */ });
    }

    disconnectedCallback() {
      clearTimeout(this._idle);
      clearTimeout(this._poll);
      clearTimeout(this._voicePoll);
      clearTimeout(this._settle);
      if (this._unfollow) this._unfollow();
      this._dropFrames();
    }

    _dropFrames() {
      for (const f of this._frames || []) URL.revokeObjectURL(f.url);
      this._frames = null;
    }

    // the frames the scrubber shows: asked for once someone is at the player, the whole series when it is made, the
    // keyframes meanwhile, the data asked again now and then until the whole one is
    _loadFrames() {
      const d = this._data;
      if (!d || !d.frames || this._framesBusy || this._framesOf === 'all') return;
      const kind = d.frames.all ? 'all' : d.frames.quick && this._framesOf !== 'quick' ? 'quick' : null;
      if (!kind) {
        const now = Date.now();
        if (now - (this._framesAsked || 0) < 5000 || (this._framesTries || 0) >= 24) return;
        this._framesAsked = now;
        this._framesTries = (this._framesTries || 0) + 1;
        this._framesBusy = true;
        fetch(base + '/video?src=' + encodeURIComponent(this.getAttribute('src') || d.original.url), { headers: { Accept: 'application/json' }, credentials: 'same-origin' })
          .then(r => r.ok ? r.json() : null)
          .then(again => {
            this._framesBusy = false;
            if (again && again.frames && (again.frames.all || (again.frames.quick && !d.frames.quick))) { d.frames = again.frames; this._loadFrames(); }
          })
          .catch(() => { this._framesBusy = false; });
        return;
      }
      this._framesBusy = true;
      fetch(d.frames[kind], { credentials: 'same-origin' })
        .then(r => r.ok ? r.arrayBuffer() : Promise.reject(new Error(r.status)))
        .then(buffer => {
          const frames = readFrames(new Uint8Array(buffer)).map(f => ({ time: f.time, url: URL.createObjectURL(new Blob([f.still], { type: 'image/webp' })) }));
          this._framesBusy = false;
          if (!this.isConnected) { for (const f of frames) URL.revokeObjectURL(f.url); return; }
          if (frames.length < 2) return;
          this._dropFrames();
          this._frames = frames;
          this._framesOf = kind;
        })
        .catch(() => { this._framesBusy = false; });
    }

    _build(data) {
      const t = words();
      this._data = data;
      if (data.width > 0 && data.height > 0) this.style.setProperty('--relatude-video-ratio', data.width + '/' + data.height);
      const title = this.getAttribute('title') || data.title || data.name || '';
      this.setAttribute('role', 'region');
      this.setAttribute('aria-label', title ? t.player + ': ' + title : t.player);
      this._root.innerHTML = '<style>' + STYLE + '</style>'
        + '<div class="box"><video playsinline></video><img class="still" alt="" hidden><div class="cap" aria-hidden="true"></div>'
        + '<button class="big" aria-label="' + t.play + '">' + icon('play') + '</button>'
        + '<div class="bar">'
        + '<button class="play" aria-label="' + t.play + '">' + icon('play') + '</button>'
        + '<div class="scrub" role="slider" tabindex="0" aria-label="' + t.seek + '" aria-valuemin="0"><div class="track"></div><div class="buf"></div><div class="done"></div><div class="knob"></div><div class="tip" aria-hidden="true" hidden><img alt="" hidden><span></span></div></div>'
        + '<span class="time">0:00 / 0:00</span>'
        + '<button class="mute" aria-label="' + t.mute + '">' + icon('volume') + '</button>'
        + '<input class="vol" type="range" min="0" max="1" step="0.05" value="1" aria-label="' + t.volume + '">'
        + '<button class="cc" aria-label="' + t.subtitles + '" aria-haspopup="menu" hidden>' + icon('cc') + '</button>'
        + '<button class="vo" aria-label="' + t.voice + '" aria-haspopup="menu" hidden>' + icon('voice') + '</button>'
        + '<button class="hd" aria-label="' + t.quality + '" aria-haspopup="menu">' + icon('gear') + '</button>'
        + '<button class="fs" aria-label="' + t.fullscreen + '">' + icon('full') + '</button>'
        + '</div><div class="menu" role="menu" hidden></div></div>';
      const $ = s => this._root.querySelector(s);
      const box = this._box = $('.box'), v = this._video = $('video');
      this._cap = $('.cap');
      this._menu = $('.menu');
      while (this.firstChild) this.removeChild(this.firstChild);

      v.poster = this.getAttribute('poster') || data.poster || '';
      v.preload = 'metadata';
      v.loop = this.hasAttribute('loop');
      if (this.hasAttribute('muted') || this.hasAttribute('autoplay')) v.muted = true;
      if (title) v.setAttribute('aria-label', title);

      const savedQuality = stored(QUALITY_KEY) || 'auto';
      this._quality = savedQuality;
      v.src = this._sourceFor(savedQuality);

      // subtitles
      this._cues = [];
      this._subtitle = 'off';
      this._pending = {};
      const offered = this._languages();
      $('.cc').hidden = offered.length === 0;
      const saved = stored(SUBTITLES_KEY);
      const wanted = this.hasAttribute('captions') || (saved && saved !== 'off');
      if (wanted && offered.length) {
        const made = offered.filter(l => l.url);
        const pick = made.find(l => l.code === saved) || made.find(l => l.code === pageLanguage()) || made.find(l => data.subtitles && l.code === data.subtitles.language) || made[0];
        if (pick) this._showSubtitles(pick.code);
      }

      // its sound in another language, where that is made
      this._voice = 'original';
      const track = this._track = document.createElement('audio');
      track.preload = 'auto';
      track.addEventListener('volumechange', () => this._update());
      $('.vo').hidden = !this._voices().length;
      const spokenLast = this._voices().find(l => l.voice.url && l.code === stored(VOICE_KEY));
      if (spokenLast) this._setVoice(spokenLast.code);

      // events
      const toggle = () => v.paused ? this._play() : v.pause();
      $('.big').addEventListener('click', toggle);
      $('.play').addEventListener('click', toggle);
      v.addEventListener('click', toggle);
      v.addEventListener('play', () => this._update());
      v.addEventListener('pause', () => this._update());
      v.addEventListener('ended', () => this._update());
      v.addEventListener('timeupdate', () => this._tick());
      v.addEventListener('progress', () => this._tick());
      v.addEventListener('loadedmetadata', () => this._tick());
      v.addEventListener('volumechange', () => this._update());
      $('.mute').addEventListener('click', () => { const s = this._heard(); s.muted = !s.muted; if (!s.muted && s.volume === 0) s.volume = 0.5; });
      $('.vol').addEventListener('input', e => { const s = this._heard(); s.volume = +e.target.value; s.muted = s.volume === 0; });
      $('.cc').addEventListener('click', e => this._openMenu('subtitles', e.currentTarget));
      $('.vo').addEventListener('click', e => this._openMenu('voice', e.currentTarget));
      $('.hd').addEventListener('click', e => this._openMenu('quality', e.currentTarget));
      $('.fs').addEventListener('click', () => this._fullscreen());
      document.addEventListener('fullscreenchange', () => this._update());

      // the scrubber: pointed at, it shows the frame and the time there; dragged, the frame stands in the video's place
      // at once while the video itself is sought one seek at a time, and to the very time when the drag ends
      const scrub = $('.scrub'), tip = $('.tip'), still = this._still = $('.still');
      let dragging = false, asked = -1;
      const length = () => isFinite(v.duration) && v.duration > 0 ? v.duration : (data.duration || 0);
      const timeAt = e => {
        const r = scrub.getBoundingClientRect();
        return Math.min(1, Math.max(0, (e.clientX - r.left) / (r.width || 1))) * length();
      };
      const showTip = (e, time) => {
        const r = scrub.getBoundingClientRect(), frame = frameAt(this._frames, time), img = tip.firstChild;
        img.hidden = !frame;
        if (frame && img.getAttribute('src') !== frame.url) img.src = frame.url;
        tip.lastChild.textContent = clock(time);
        tip.hidden = false;
        // kept inside the player
        const half = tip.offsetWidth / 2, box = this._box.getBoundingClientRect();
        tip.style.left = Math.min(box.right - r.left - half - 4, Math.max(box.left - r.left + half + 4, e.clientX - r.left)) + 'px';
      };
      const seek = (time, exact) => {
        asked = time;
        if (!exact && v.fastSeek) v.fastSeek(time); else v.currentTime = time;
      };
      const scrubTo = e => {
        const time = this._want = timeAt(e);
        const frame = frameAt(this._frames, time);
        if (frame) { if (still.getAttribute('src') !== frame.url) still.src = frame.url; still.hidden = false; }
        if (!v.seeking) seek(time, false);
        showTip(e, time);
        this._tick();
      };
      const settle = () => { this._scrubbing = false; still.hidden = true; this._tick(); };
      const end = e => {
        if (!dragging) return;
        dragging = false;
        if (e.type === 'pointerup' && length() > 0) seek(this._want, true);
        if (!scrub.matches(':hover')) tip.hidden = true;
        // the frame stays until the video shows the time, or a moment at most
        clearTimeout(this._settle);
        this._settle = setTimeout(settle, 1500);
      };
      v.addEventListener('seeked', () => {
        if (!this._scrubbing) return;
        if (dragging) { if (Math.abs(this._want - asked) > 0.05) seek(this._want, false); return; }
        if (Math.abs(this._want - asked) > 0.001) { seek(this._want, true); return; }
        clearTimeout(this._settle);
        settle();
      });
      scrub.addEventListener('pointerdown', e => {
        if (e.button > 0 || length() <= 0) return;
        dragging = this._scrubbing = true;
        clearTimeout(this._settle);
        scrub.setPointerCapture(e.pointerId);
        this._loadFrames();
        scrubTo(e);
      });
      scrub.addEventListener('pointermove', e => {
        if (dragging) scrubTo(e);
        else if (e.pointerType !== 'touch' && length() > 0) { this._loadFrames(); showTip(e, timeAt(e)); }
      });
      scrub.addEventListener('pointerleave', () => { if (!dragging) tip.hidden = true; });
      scrub.addEventListener('pointerup', end);
      scrub.addEventListener('pointercancel', end);
      box.addEventListener('pointerenter', () => this._loadFrames());
      v.addEventListener('play', () => this._loadFrames());

      // controls fade while it plays and the pointer rests
      const awake = () => {
        box.classList.remove('idle');
        clearTimeout(this._idle);
        this._idle = setTimeout(() => { if (!v.paused && this._menu.hidden) box.classList.add('idle'); }, IDLE_AFTER);
      };
      box.addEventListener('pointermove', awake);
      box.addEventListener('pointerdown', awake);
      box.addEventListener('focusin', awake);
      box.addEventListener('pointerleave', () => { if (!v.paused && this._menu.hidden) box.classList.add('idle'); });
      this.addEventListener('keydown', e => this._key(e, awake));
      this._root.addEventListener('pointerdown', e => {
        if (!this._menu.hidden && !this._menu.contains(e.target) && !e.target.closest('.cc,.vo,.hd')) this._closeMenu();
      });

      if (this.hasAttribute('autoplay')) {
        v.autoplay = true;
        this._play();
      }
      this._update();
    }

    _languages() {
      const d = this._data, list = [];
      if (d.subtitles) list.push({ code: d.subtitles.language, label: d.subtitles.label, url: d.subtitles.url, spoken: true });
      for (const l of d.languages || []) list.push({ code: l.code, label: l.label, url: l.url });
      return list;
    }

    /** The languages it can be heard in besides the one spoken. */
    _voices() { return (this._data.languages || []).filter(l => l.voice); }

    /** What is heard: the video, or the sound in its place. The other one is silent. */
    _heard() { return this._voiced ? this._track : this._video; }

    _setVoice(code) {
      const v = this._video, track = this._track, lang = this._voices().find(l => l.code === code);
      if (this._unfollow) { this._unfollow(); this._unfollow = null; }
      this._voice = lang ? code : 'original';
      store(VOICE_KEY, this._voice);
      if (lang && lang.voice.url) {
        if (track.getAttribute('src') !== lang.voice.url) track.src = lang.voice.url;
        this._unfollow = followVideo(v, track, on => {
          const from = on ? v : track, to = on ? track : v;
          to.volume = from.volume;
          to.muted = from.muted;
          this._voiced = on;
          if (on) v.muted = true;
          this._update();
        });
      } else if (lang) {
        this._prepareVoice(lang);
      }
      this._update();
    }

    // asks the server to make the sound in that language, and asks again until it is made
    _prepareVoice(lang) {
      const key = 'voice ' + lang.code;
      if (this._pending[key] && this._pending[key] !== 'failed') return;
      this._pending[key] = 'working';
      const failed = () => { this._pending[key] = 'failed'; if (this._voice === lang.code) this._voice = 'original'; this._update(); };
      const ask = () => fetch(base + '/video/voice?src=' + encodeURIComponent(this.getAttribute('src') || this._data.original.url) + '&language=' + encodeURIComponent(lang.code),
        { method: 'POST', credentials: 'same-origin', headers: { Accept: 'application/json' } })
        .then(r => r.json())
        .then(answer => {
          if (answer.state === 'ready' && answer.url) {
            delete this._pending[key];
            lang.voice.url = answer.url;
            if (this._voice === lang.code) this._setVoice(lang.code);
          } else if (answer.state === 'working') {
            this._pending[key] = answer.percent > 0 ? answer.percent + '%' : 'working';
            this._voicePoll = setTimeout(ask, 2000);
          } else failed();
          this._renderMenu();
        })
        .catch(() => { failed(); this._renderMenu(); });
      ask();
    }

    _sourceFor(choice) {
      const d = this._data;
      const made = (d.qualities || []).filter(q => q.ready);
      if (choice === 'original' || !made.length) return d.original.url;
      if (choice !== 'auto') {
        const q = made.find(q => String(q.height) === String(choice));
        if (q) return q.url;
      }
      const height = (this.getBoundingClientRect().height || 360) * (window.devicePixelRatio || 1);
      const q = chooseQuality(made, height);
      return q ? q.url : d.original.url;
    }

    _play() {
      const p = this._video.play();
      if (p && p.catch) p.catch(() => { /* a browser that refuses to play with sound: the play button stays */ });
    }

    _setQuality(choice) {
      const v = this._video, url = this._sourceFor(choice);
      this._quality = choice;
      store(QUALITY_KEY, choice);
      if (v.currentSrc === new URL(url, location.href).href) return;
      const time = v.currentTime, playing = !v.paused;
      v.src = url;
      v.addEventListener('loadedmetadata', () => {
        v.currentTime = time;
        if (playing) this._play();
      }, { once: true });
    }

    _showSubtitles(code) {
      this._subtitle = code;
      store(SUBTITLES_KEY, code);
      this._cues = [];
      this._cap.innerHTML = '';
      if (code === 'off') { this._update(); return; }
      const lang = this._languages().find(l => l.code === code);
      if (!lang) return;
      if (lang.url) {
        // a file still being written from its transcript answers a note and no cues: asked again a few times
        const load = tries => fetch(lang.url, { credentials: 'same-origin' }).then(r => r.ok ? r.text() : '').then(text => {
          if (this._subtitle !== code) return;
          this._cues = parseVtt(text);
          if (!this._cues.length && /^WEBVTT\s+NOTE/.test(text) && tries > 0) this._poll = setTimeout(() => load(tries - 1), 1500);
          this._tick();
        }).catch(() => { });
        load(5);
      } else {
        this._prepare(lang);
      }
      this._update();
    }

    // asks the server to translate the subtitles, and asks again until they are made
    _prepare(lang) {
      if (this._pending[lang.code] === 'working') return;
      this._pending[lang.code] = 'working';
      this._renderMenu();
      const ask = () => fetch(base + '/video/subtitles?src=' + encodeURIComponent(this.getAttribute('src') || this._data.original.url) + '&language=' + encodeURIComponent(lang.code),
        { method: 'POST', credentials: 'same-origin', headers: { Accept: 'application/json' } })
        .then(r => r.json())
        .then(answer => {
          if (answer.state === 'ready' && answer.url) {
            delete this._pending[lang.code];
            const known = (this._data.languages || []).find(l => l.code === lang.code);
            if (known) known.url = answer.url;
            if (this._subtitle === lang.code) this._showSubtitles(lang.code);
            this._renderMenu();
          } else if (answer.state === 'failed') {
            this._pending[lang.code] = 'failed';
            this._renderMenu();
          } else {
            this._poll = setTimeout(ask, 1500);
          }
        })
        .catch(() => { this._pending[lang.code] = 'failed'; this._renderMenu(); });
      ask();
    }

    _openMenu(kind, button) {
      if (!this._menu.hidden && this._menuKind === kind) { this._closeMenu(); return; }
      this._menuKind = kind;
      this._menuButton = button;
      this._menu.hidden = false;
      button.setAttribute('aria-expanded', 'true');
      this._renderMenu();
      const first = this._menu.querySelector('[aria-checked=true]') || this._menu.querySelector('button');
      if (first) first.focus();
    }

    _closeMenu() {
      if (this._menu.hidden) return;
      this._menu.hidden = true;
      if (this._menuButton) { this._menuButton.setAttribute('aria-expanded', 'false'); this._menuButton.focus(); }
    }

    _renderMenu() {
      if (!this._menu || this._menu.hidden) return;
      const t = words(), menu = this._menu;
      const items = [];
      if (this._menuKind === 'subtitles') {
        items.push({ value: 'off', label: t.off, checked: this._subtitle === 'off' });
        for (const l of this._languages()) {
          const state = this._pending[l.code];
          items.push({ value: l.code, label: l.label, checked: this._subtitle === l.code, note: state === 'working' ? t.preparing : state === 'failed' ? t.failed : '' });
        }
      } else if (this._menuKind === 'voice') {
        items.push({ value: 'original', label: this._data.subtitles.label, checked: this._voice === 'original', note: t.original });
        for (const l of this._voices()) {
          const state = this._pending['voice ' + l.code];
          items.push({ value: l.code, label: l.label, checked: this._voice === l.code, note: !state ? '' : state === 'failed' ? t.failed : t.preparing + (state === 'working' ? '' : ' ' + state) });
        }
      } else {
        items.push({ value: 'auto', label: t.auto, checked: this._quality === 'auto' });
        for (const q of (this._data.qualities || []).filter(q => q.ready).sort((a, b) => b.height - a.height)) items.push({ value: String(q.height), label: q.label, checked: this._quality === String(q.height) });
        items.push({ value: 'original', label: t.original, checked: this._quality === 'original' });
      }
      menu.innerHTML = '<h3>' + (this._menuKind === 'subtitles' ? t.subtitles : this._menuKind === 'voice' ? t.voice : t.quality) + '</h3>';
      for (const item of items) {
        const b = document.createElement('button');
        b.setAttribute('role', 'menuitemradio');
        b.setAttribute('aria-checked', item.checked ? 'true' : 'false');
        b.textContent = item.label;
        if (item.note) { const small = document.createElement('small'); small.textContent = item.note; b.appendChild(small); }
        b.addEventListener('click', () => {
          if (this._menuKind === 'subtitles') this._showSubtitles(item.value);
          else if (this._menuKind === 'voice') this._setVoice(item.value);
          else this._setQuality(item.value);
          this._renderMenu();
        });
        menu.appendChild(b);
      }
    }

    _fullscreen() {
      if (document.fullscreenElement === this) document.exitFullscreen();
      else if (this.requestFullscreen) this.requestFullscreen().catch(() => { });
      else if (this._video.webkitEnterFullscreen) this._video.webkitEnterFullscreen();
    }

    _key(e, awake) {
      if (e.ctrlKey || e.metaKey || e.altKey) return;
      const v = this._video, s = this._heard(), path = e.composedPath();
      const inMenu = !this._menu.hidden && path.includes(this._menu);
      if (e.key === 'Escape' && !this._menu.hidden) { e.preventDefault(); this._closeMenu(); return; }
      if (inMenu) {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
          e.preventDefault();
          const all = [...this._menu.querySelectorAll('button')], at = all.indexOf(this._root.activeElement);
          const next = all[(at + (e.key === 'ArrowDown' ? 1 : all.length - 1)) % all.length];
          if (next) next.focus();
        }
        return;
      }
      const onButton = path[0] && path[0].tagName === 'BUTTON';
      const onSlider = path[0] && path[0].classList && path[0].classList.contains('scrub');
      const onVolume = path[0] && path[0].classList && path[0].classList.contains('vol');
      let handled = true;
      switch (e.key) {
        case ' ': if (onButton) handled = false; else (v.paused ? this._play() : v.pause()); break;
        case 'k': case 'K': v.paused ? this._play() : v.pause(); break;
        case 'ArrowLeft': if (onVolume) handled = false; else v.currentTime = Math.max(0, v.currentTime - 5); break;
        case 'ArrowRight': if (onVolume) handled = false; else v.currentTime = Math.min(v.duration || 0, v.currentTime + 5); break;
        case 'ArrowUp': if (onVolume) handled = false; else { s.volume = Math.min(1, s.volume + 0.1); s.muted = false; } break;
        case 'ArrowDown': if (onVolume) handled = false; else s.volume = Math.max(0, s.volume - 0.1); break;
        case 'Home': if (onSlider) v.currentTime = 0; else handled = false; break;
        case 'End': if (onSlider && isFinite(v.duration)) v.currentTime = v.duration; else handled = false; break;
        case 'm': case 'M': s.muted = !s.muted; break;
        case 'c': case 'C': this._toggleSubtitles(); break;
        case 'f': case 'F': this._fullscreen(); break;
        default: handled = false;
      }
      if (handled) { e.preventDefault(); awake(); this._tick(); }
    }

    _toggleSubtitles() {
      const offered = this._languages();
      if (!offered.length) return;
      if (this._subtitle !== 'off') { this._showSubtitles('off'); return; }
      const made = offered.filter(l => l.url);
      const pick = made.find(l => l.code === pageLanguage()) || made[0] || offered[0];
      this._showSubtitles(pick.code);
    }

    _tick() {
      const v = this._video;
      if (!v) return;
      const duration = isFinite(v.duration) ? v.duration : (this._data.duration || 0);
      // while the scrubber is dragged, where it is dragged to, which the video comes to after
      const now = this._scrubbing ? this._want : v.currentTime;
      const share = duration > 0 ? now / duration : 0;
      const $ = s => this._root.querySelector(s);
      $('.done').style.width = share * 100 + '%';
      $('.knob').style.left = share * 100 + '%';
      const scrub = $('.scrub');
      scrub.setAttribute('aria-valuemax', String(Math.round(duration)));
      scrub.setAttribute('aria-valuenow', String(Math.round(now)));
      scrub.setAttribute('aria-valuetext', clock(now) + ' / ' + clock(duration));
      if (v.buffered.length && duration > 0) $('.buf').style.width = v.buffered.end(v.buffered.length - 1) / duration * 100 + '%';
      $('.time').textContent = clock(now) + ' / ' + clock(duration);
      const said = this._subtitle !== 'off' ? cueText(this._cues, v.currentTime) : '';
      if (this._cap.dataset.said !== said) {
        this._cap.dataset.said = said;
        this._cap.innerHTML = '';
        if (said) { const span = document.createElement('span'); span.textContent = said; this._cap.appendChild(span); }
      }
    }

    _update() {
      const v = this._video, t = words();
      if (!v) return;
      const $ = s => this._root.querySelector(s);
      this._box.classList.toggle('playing', !v.paused);
      if (!v.paused) this._box.classList.add('started');
      else this._box.classList.remove('idle');
      const play = $('.play');
      play.innerHTML = icon(v.paused ? 'play' : 'pause');
      play.setAttribute('aria-label', v.paused ? t.play : t.pause);
      const mute = $('.mute'), sound = this._heard();
      mute.innerHTML = icon(sound.muted || sound.volume === 0 ? 'muted' : 'volume');
      mute.setAttribute('aria-label', sound.muted ? t.unmute : t.mute);
      $('.vol').value = sound.muted ? 0 : sound.volume;
      $('.vo').classList.toggle('on', this._voice !== 'original');
      $('.cc').classList.toggle('on', this._subtitle !== 'off');
      $('.cc').setAttribute('aria-pressed', this._subtitle !== 'off' ? 'true' : 'false');
      const full = document.fullscreenElement === this, fs = $('.fs');
      fs.innerHTML = icon(full ? 'exit' : 'full');
      fs.setAttribute('aria-label', full ? t.exitFullscreen : t.fullscreen);
      this._tick();
    }
  }

  RelatudeVideo.core = { parseTime, parseVtt, cueText, chooseQuality, clock, readFrames, frameAt, followVideo };
  customElements.define('relatude-video', RelatudeVideo);
})();
