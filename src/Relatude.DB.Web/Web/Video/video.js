// The video player of Relatude.DB.Web: makes a player of every <relatude-video src="…"> on the page, with subtitles
// and qualities to choose. Plain JavaScript, no dependencies; served by the site at {path}/video.js.
(() => {
  'use strict';
  if (window.customElements == null || customElements.get('relatude-video')) return;

  const me = document.currentScript;
  const base = me && me.src ? new URL('.', me.src).pathname.replace(/\/$/, '') : '/relatude.web';
  const QUALITY_KEY = 'relatude.video.quality';
  const SUBTITLES_KEY = 'relatude.video.subtitles';
  const IDLE_AFTER = 2500;

  const WORDS = {
    en: { play: 'Play', pause: 'Pause', mute: 'Mute', unmute: 'Unmute', volume: 'Volume', seek: 'Seek', subtitles: 'Subtitles', off: 'Off', quality: 'Quality', auto: 'Auto', original: 'Original', fullscreen: 'Full screen', exitFullscreen: 'Exit full screen', preparing: 'Preparing…', failed: 'Could not be made', player: 'Video player' },
    nb: { play: 'Spill av', pause: 'Pause', mute: 'Lyd av', unmute: 'Lyd på', volume: 'Volum', seek: 'Spol', subtitles: 'Undertekster', off: 'Av', quality: 'Kvalitet', auto: 'Automatisk', original: 'Original', fullscreen: 'Fullskjerm', exitFullscreen: 'Avslutt fullskjerm', preparing: 'Forbereder…', failed: 'Kunne ikke lages', player: 'Videospiller' },
    sv: { play: 'Spela', pause: 'Pausa', mute: 'Ljud av', unmute: 'Ljud på', volume: 'Volym', seek: 'Spola', subtitles: 'Undertexter', off: 'Av', quality: 'Kvalitet', auto: 'Automatisk', original: 'Original', fullscreen: 'Helskärm', exitFullscreen: 'Avsluta helskärm', preparing: 'Förbereder…', failed: 'Kunde inte skapas', player: 'Videospelare' },
    da: { play: 'Afspil', pause: 'Pause', mute: 'Lyd fra', unmute: 'Lyd til', volume: 'Lydstyrke', seek: 'Spol', subtitles: 'Undertekster', off: 'Fra', quality: 'Kvalitet', auto: 'Automatisk', original: 'Original', fullscreen: 'Fuld skærm', exitFullscreen: 'Afslut fuld skærm', preparing: 'Forbereder…', failed: 'Kunne ikke laves', player: 'Videoafspiller' },
    de: { play: 'Abspielen', pause: 'Pause', mute: 'Stumm', unmute: 'Ton an', volume: 'Lautstärke', seek: 'Spulen', subtitles: 'Untertitel', off: 'Aus', quality: 'Qualität', auto: 'Automatisch', original: 'Original', fullscreen: 'Vollbild', exitFullscreen: 'Vollbild beenden', preparing: 'Wird vorbereitet…', failed: 'Konnte nicht erstellt werden', player: 'Videoplayer' },
    fr: { play: 'Lire', pause: 'Pause', mute: 'Couper le son', unmute: 'Activer le son', volume: 'Volume', seek: 'Avancer', subtitles: 'Sous-titres', off: 'Désactivés', quality: 'Qualité', auto: 'Automatique', original: 'Originale', fullscreen: 'Plein écran', exitFullscreen: 'Quitter le plein écran', preparing: 'Préparation…', failed: 'Impossible à créer', player: 'Lecteur vidéo' },
    es: { play: 'Reproducir', pause: 'Pausa', mute: 'Silenciar', unmute: 'Activar sonido', volume: 'Volumen', seek: 'Buscar', subtitles: 'Subtítulos', off: 'Desactivados', quality: 'Calidad', auto: 'Automática', original: 'Original', fullscreen: 'Pantalla completa', exitFullscreen: 'Salir de pantalla completa', preparing: 'Preparando…', failed: 'No se pudo crear', player: 'Reproductor de vídeo' },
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
    }

    _build(data) {
      const t = words();
      this._data = data;
      if (data.width > 0 && data.height > 0) this.style.setProperty('--relatude-video-ratio', data.width + '/' + data.height);
      const title = this.getAttribute('title') || data.title || data.name || '';
      this.setAttribute('role', 'region');
      this.setAttribute('aria-label', title ? t.player + ': ' + title : t.player);
      this._root.innerHTML = '<style>' + STYLE + '</style>'
        + '<div class="box"><video playsinline></video><div class="cap" aria-hidden="true"></div>'
        + '<button class="big" aria-label="' + t.play + '">' + icon('play') + '</button>'
        + '<div class="bar">'
        + '<button class="play" aria-label="' + t.play + '">' + icon('play') + '</button>'
        + '<div class="scrub" role="slider" tabindex="0" aria-label="' + t.seek + '" aria-valuemin="0"><div class="track"></div><div class="buf"></div><div class="done"></div><div class="knob"></div></div>'
        + '<span class="time">0:00 / 0:00</span>'
        + '<button class="mute" aria-label="' + t.mute + '">' + icon('volume') + '</button>'
        + '<input class="vol" type="range" min="0" max="1" step="0.05" value="1" aria-label="' + t.volume + '">'
        + '<button class="cc" aria-label="' + t.subtitles + '" aria-haspopup="menu" hidden>' + icon('cc') + '</button>'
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
      $('.mute').addEventListener('click', () => { v.muted = !v.muted; if (!v.muted && v.volume === 0) v.volume = 0.5; });
      $('.vol').addEventListener('input', e => { v.volume = +e.target.value; v.muted = v.volume === 0; });
      $('.cc').addEventListener('click', e => this._openMenu('subtitles', e.currentTarget));
      $('.hd').addEventListener('click', e => this._openMenu('quality', e.currentTarget));
      $('.fs').addEventListener('click', () => this._fullscreen());
      document.addEventListener('fullscreenchange', () => this._update());

      const scrub = $('.scrub');
      let dragging = false;
      const seekTo = e => {
        const r = scrub.getBoundingClientRect();
        const share = Math.min(1, Math.max(0, (e.clientX - r.left) / r.width));
        if (isFinite(v.duration)) v.currentTime = share * v.duration;
        this._tick();
      };
      scrub.addEventListener('pointerdown', e => { dragging = true; scrub.setPointerCapture(e.pointerId); seekTo(e); });
      scrub.addEventListener('pointermove', e => { if (dragging) seekTo(e); });
      scrub.addEventListener('pointerup', () => { dragging = false; });
      scrub.addEventListener('pointercancel', () => { dragging = false; });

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
        if (!this._menu.hidden && !this._menu.contains(e.target) && !e.target.closest('.cc,.hd')) this._closeMenu();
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
      } else {
        items.push({ value: 'auto', label: t.auto, checked: this._quality === 'auto' });
        for (const q of (this._data.qualities || []).filter(q => q.ready).sort((a, b) => b.height - a.height)) items.push({ value: String(q.height), label: q.label, checked: this._quality === String(q.height) });
        items.push({ value: 'original', label: t.original, checked: this._quality === 'original' });
      }
      menu.innerHTML = '<h3>' + (this._menuKind === 'subtitles' ? t.subtitles : t.quality) + '</h3>';
      for (const item of items) {
        const b = document.createElement('button');
        b.setAttribute('role', 'menuitemradio');
        b.setAttribute('aria-checked', item.checked ? 'true' : 'false');
        b.textContent = item.label;
        if (item.note) { const small = document.createElement('small'); small.textContent = item.note; b.appendChild(small); }
        b.addEventListener('click', () => {
          if (this._menuKind === 'subtitles') this._showSubtitles(item.value);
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
      const v = this._video, path = e.composedPath();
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
        case 'ArrowUp': if (onVolume) handled = false; else { v.volume = Math.min(1, v.volume + 0.1); v.muted = false; } break;
        case 'ArrowDown': if (onVolume) handled = false; else v.volume = Math.max(0, v.volume - 0.1); break;
        case 'Home': if (onSlider) v.currentTime = 0; else handled = false; break;
        case 'End': if (onSlider && isFinite(v.duration)) v.currentTime = v.duration; else handled = false; break;
        case 'm': case 'M': v.muted = !v.muted; break;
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
      const share = duration > 0 ? v.currentTime / duration : 0;
      const $ = s => this._root.querySelector(s);
      $('.done').style.width = share * 100 + '%';
      $('.knob').style.left = share * 100 + '%';
      const scrub = $('.scrub');
      scrub.setAttribute('aria-valuemax', String(Math.round(duration)));
      scrub.setAttribute('aria-valuenow', String(Math.round(v.currentTime)));
      scrub.setAttribute('aria-valuetext', clock(v.currentTime) + ' / ' + clock(duration));
      if (v.buffered.length && duration > 0) $('.buf').style.width = v.buffered.end(v.buffered.length - 1) / duration * 100 + '%';
      $('.time').textContent = clock(v.currentTime) + ' / ' + clock(duration);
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
      const mute = $('.mute');
      mute.innerHTML = icon(v.muted || v.volume === 0 ? 'muted' : 'volume');
      mute.setAttribute('aria-label', v.muted ? t.unmute : t.mute);
      $('.vol').value = v.muted ? 0 : v.volume;
      $('.cc').classList.toggle('on', this._subtitle !== 'off');
      $('.cc').setAttribute('aria-pressed', this._subtitle !== 'off' ? 'true' : 'false');
      const full = document.fullscreenElement === this, fs = $('.fs');
      fs.innerHTML = icon(full ? 'exit' : 'full');
      fs.setAttribute('aria-label', full ? t.exitFullscreen : t.fullscreen);
      this._tick();
    }
  }

  RelatudeVideo.core = { parseTime, parseVtt, cueText, chooseQuality, clock };
  customElements.define('relatude-video', RelatudeVideo);
})();
