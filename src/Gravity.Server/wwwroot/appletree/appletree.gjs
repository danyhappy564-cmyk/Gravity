/* AppleTree — Gravity 관리 페이지 안의 세트 편집 탭. 기본은 꺼짐(state.addons.appletree).
 * 페이지가 meta.addons를 보고 이 파일을 불러 붙인다. 값은 Gravity state.appletree에 바로 쓰고 GravityHost.touch()로
 * Gravity 저장 바를 쓴다(따로 저장 단추·설정 파일 없음). 외부 파일 없음, 이모지 아이콘 없음. */
(function () {
  'use strict';
  const H = (typeof GravityHost !== 'undefined' && GravityHost) || (typeof window !== 'undefined' && window.GravityHost);
  if (!H || typeof H.addTab !== 'function') return;
  const T = H.T, tr = o => H.tr(o), esc = s => H.esc(s), fmt = (s, o) => H.fmt(s, o);

  const SLOTS = [
    ['Headwear', T('헬멧', 'Helmet')], ['Earpiece', T('헤드셋', 'Headset')], ['FaceCover', T('마스크', 'Face')], ['Eyewear', T('안경', 'Eyewear')],
    ['ArmBand', T('완장', 'Armband')], ['ArmorVest', T('방탄복', 'Armor')], ['TacticalVest', T('조끼', 'Rig')], ['Backpack', T('가방', 'Backpack')],
    ['FirstPrimaryWeapon', T('주무기 1', 'Primary 1')], ['SecondPrimaryWeapon', T('주무기 2', 'Primary 2')], ['Holster', T('권총', 'Pistol')], ['Scabbard', T('칼', 'Melee')],
    ['Pockets', T('주머니', 'Pockets')]];
  const WEAPON = new Set(['FirstPrimaryWeapon', 'SecondPrimaryWeapon', 'Holster']);
  // 벨트 칸(2.0.6): 벨트를 더하는 모드가 있을 때만 보인다(카탈로그에 벨트 아이템이 있을 때). 게임에서 벨트는 완장과 같은 자리라
  // 저장은 늘 ArmBand 하나, 화면에서만 완장·벨트 두 칸으로 나눈다. 지금 보는 쪽 = ui.belt.
  const BELT = T('벨트', 'Belt');
  let beltFor = null, beltIds = new Set();
  const belts = () => { const c = ui.cat || H.catalog() || null, n = c ? c.length : 0; if (!beltFor || beltFor[0] !== c || beltFor[1] !== n) { beltFor = [c, n]; beltIds = new Set((c || []).filter(x => x && x.slot === 'belt').map(x => x.id)); } return beltIds; };
  const beltOn = () => belts().size > 0;
  const isBeltVal = v => modeOf(v) === 'fixed' && belts().has(v.items[0]._tpl);
  const beltView = k => k === 'ArmBand' && !!ui.belt && beltOn();
  // 칸 고르기: 'Belt'는 화면 이름일 뿐이라 ArmBand로 바꾼다. 그림(안에 든 것 등)을 눌러 들어오면(auto) 지금 찬 것을 따른다.
  function selSlot(k, auto) { ui.belt = k === 'Belt' || (!!auto && k === 'ArmBand' && isBeltVal(slotVal(cur(), 'ArmBand'))); ui.slot = k === 'Belt' ? 'ArmBand' : k; ui.q = ''; }
  // 그 칸 고르기 목록: 완장 칸에는 벨트를, 벨트 칸에는 완장을 섞지 않는다
  const inSlot = (x, k) => (x.equipmentSlots || []).includes(k) && (k !== 'ArmBand' || belts().has(x.id) === beltView(k));
  const slotName = (k, v) => (k === 'ArmBand' && isBeltVal(v) ? BELT : (SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1]);
  const SIDES = [['any', T('모든 진영', 'Any side')], ['usec', T('USEC 전용', 'USEC only')], ['bear', T('BEAR 전용', 'BEAR only')]];
  const ui = { sel: null, slot: 'Headwear', role: 'usec', tier: 'any', q: '', panel: '', profiles: null, profile: '', code: '', paste: '', checks: {}, opts: {}, kinds: null, cat: null, clothing: null, busy: '', cp: { r: {}, t: {} }, packs: null,
    // 2차 후기: 탭(세트·배치·통계·설정), 세트 목록 거르기·그룹 접기, 통계 보기
    tab: '', sf: { q: '', side: '', tier: '', group: '' }, fold: null, addsOpen: false, sv: 'set', tipOpen: false };
  const TABS = [['sets', T('세트', 'Sets')], ['place', T('배치', 'Placement')], ['roll', T('봇 미리보기', 'Bot preview')], ['stats', T('통계', 'Stats')], ['opts', T('설정', 'Settings')]];
  const lsGet = (k, d) => { try { const v = localStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch (_) { return d; } };
  const lsSet = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); } catch (_) { } };

  /* ---------- state ---------- */
  // 그리기는 peek(읽기만), 고칠 때만 edit(없으면 만듦) — 화면을 열기만 해도 "바뀐 값"이 생기지 않게.
  const peek = () => { const a = H.state().appletree; return a && typeof a === 'object' ? a : { on: false, sets: [], place: {} }; };
  function edit() {
    const s = H.state();
    if (!s.appletree || typeof s.appletree !== 'object') s.appletree = { on: false, sets: [], place: {} };
    const a = s.appletree;
    if (!Array.isArray(a.sets)) a.sets = [];
    if (!a.place || typeof a.place !== 'object') a.place = {};
    return a;
  }
  const sets = () => (Array.isArray(peek().sets) ? peek().sets : []);
  const featureOn = () => { const a = H.state().addons; return !!(a && a.appletree); };
  // 켜면 세트 사용도 같이 켠다(스위치 두 개를 찾아다니지 않게). 끌 때 세트는 그대로 둔다.
  function setFeature(on) { const s = H.state(); if (!s.addons || typeof s.addons !== 'object') s.addons = {}; s.addons.appletree = !!on; if (on) edit().on = true; }
  // 새 세트 기본 이름("새 세트 3"/"New set 3")은 지금 언어로 보여 준다(5차 후기 — 만든 때 언어로 굳어 있었음)
  const sName = s => { const n = String((s && s.name) || ''), m = /^(?:새 세트|New set) (\d+)$/.exec(n); return m ? tr(T('새 세트', 'New set')) + ' ' + m[1] : n || String((s && s.id) || ''); };
  const cur = () => sets().find(s => s && s.id === ui.sel) || sets()[0] || null;
  const curEdit = () => { const a = edit(); return a.sets.find(s => s && s.id === ui.sel) || a.sets[0] || null; };
  const newId = () => 'u' + Date.now().toString(36).slice(-6) + Math.random().toString(36).slice(2, 5);
  function done(setId) { H.touch(); if (setId) queueCheck(setId); H.rerender(); }
  // 이름표에 없는 아이템(주머니 등)은 긴 id 대신 짧은 꼬리만 보인다
  const name = id => { let n = id; try { n = H.itemName(id) || id; } catch (_) { }
    if (n === id) { const b = ui.briefs && ui.briefs[id]; if (b && (b.ko || b.en)) return tr(T(b.ko || b.en, b.en || b.ko)); }
    return n === id && /^[0-9a-f]{24}$/i.test(String(id)) ? tr(T('아이템', 'Item')) + ' …' + String(id).slice(-6) : n; };

  /* ---------- 서버 ---------- */
  const api = (path, body) => H.api('appletree', path, body);
  // 몇 초마다 되풀이하는 읽기(사진 진행·새 사진 받기)는 조용한 주소로 — SPT 서버 창 요청 기록에 안 찍힘(Gravity가 모르면 보통 주소)
  const apiQuiet = (path, body) => H.api('appletree', path, body, { quiet: true });
  const pageHidden = () => { try { return typeof document !== 'undefined' && document.hidden; } catch (_) { return false; } };
  // 탭이 숨으면 되풀이 읽기를 멈추고, 다시 보이면 한 번 그려서 다시 건다(사진 진행·새 사진 받기)
  try { document.addEventListener('visibilitychange', () => { if (!document.hidden && isOpen()) H.rerender(); }); } catch (_) { }
  const timers = {};
  function queueCheck(id) {
    clearTimeout(timers[id]);
    timers[id] = setTimeout(async () => {
      const s = sets().find(x => x.id === id); if (!s) return;
      const r = await apiQuiet('check', { set: s, role: ui.role, tier: ui.tier === 'any' ? 6 : +ui.tier, allowClash: !!peek().allowClash });
      if (r && !r.error) { ui.checks[id] = { problems: r.problems || [], notes: r.notes || [] }; if (isOpen()) H.rerender(); }
    }, 400);
  }
  const isOpen = () => { try { return typeof page !== 'undefined' && page === 'appletree'; } catch (_) { return false; } };
  async function loadClothing() {
    if (ui.clothList || ui.busyCloth) return;
    ui.busyCloth = true;
    const r = await apiQuiet('clothing');
    ui.busyCloth = false;
    if (r && !r.error && Array.isArray(r.clothing)) { ui.clothList = r.clothing; if (isOpen()) H.rerender(); }
  }
  async function loadCatalog() {
    if (ui.cat || ui.catLoading) return;
    const c = H.catalog(); if (c) { ui.cat = c; ui.clothing = H.clothing() || []; return; }
    if (typeof fetch !== 'function') return;
    // Gravity 페이지도 같은 카탈로그(2.6MB)를 받는 중 — 잠깐 기다렸다가 그걸 쓰고, 그래도 없을 때만 직접 받음(5차 후기: 한 번 열 때 3번 받던 것)
    ui.catLoading = true;
    try {
      for (let i = 0; i < 4 && !H.catalog(); i++) await new Promise(r => setTimeout(r, 400));
      const g = H.catalog();
      if (g) { ui.cat = g; ui.clothing = H.clothing() || []; }
      else { const r = await fetch('api/gear/catalog'); if (r.ok) { const j = await r.json(); ui.cat = j.items || []; ui.clothing = j.clothing || []; } }
    } catch (_) { }
    ui.catLoading = false; if (isOpen()) H.rerender();
  }
  async function loadOptions(tpl) {
    if (!tpl || ui.opts[tpl]) return;
    ui.opts[tpl] = { ammo: [], mags: [], loading: true };
    const r = await apiQuiet('options?weapon=' + encodeURIComponent(tpl));
    ui.opts[tpl] = r && !r.error ? { ammo: r.ammo || [], mags: r.mags || [] } : { ammo: [], mags: [] };
    if (r && r.items && typeof r.items === 'object') Object.assign(ui.briefs, r.items); // 탄창 크기·용량(탄창 줄)
    if (isOpen()) H.rerender();
  }
  async function loadKinds() {
    if (ui.kinds) return; ui.kinds = { meds: [], grenades: [], loading: true };
    const r = await apiQuiet('kinds'); ui.kinds = r && !r.error ? { meds: r.meds || [], grenades: r.grenades || [] } : { meds: [], grenades: [] };
    if (isOpen()) H.rerender();
  }
  async function loadProfiles() {
    ui.busy = 'profiles'; const r = await api('profiles'); ui.busy = '';
    ui.profiles = r && !r.error ? r.profiles || [] : []; if (!ui.profile && ui.profiles[0]) ui.profile = ui.profiles[0].id;
    if (isOpen()) H.rerender();
  }
  async function loadPacks() {
    ui.busy = 'packs'; const r = await api('packs'); ui.busy = '';
    ui.packs = r && !r.error && Array.isArray(r.packs) ? r.packs : [];
    if (isOpen()) H.rerender();
  }
  function addSets(list) {
    const a = edit(); let last = null, replaced = 0, added = 0;
    for (const s of list || []) {
      if (!s || !s.id) continue;
      const i = a.sets.findIndex(x => x && x.id === s.id);
      if (i >= 0) { a.sets[i] = Object.assign({}, a.sets[i], { name: s.name, slots: s.slots }); replaced++; }
      else { if (a.sets.length >= 200) break; a.sets.push(s); added++; }
      last = s.id;
    }
    if (last) ui.sel = last;
    H.toast(tr(fmt(tr(T('세트 {a}개 추가, {r}개 고침', 'Added {a} set(s), updated {r}')), { a: added, r: replaced })));
    done(last);
  }

  /* ---------- 움직임(4차 후기 2-2~2-4번): 넣기·끌어 옮기기·펼치기. Gravity 위 "모션" 단추·움직임 줄이기를 따름 ---------- */
  ui.fx = {};
  const fxOn = () => { try { if (typeof H.anim !== 'function' || !H.anim()) return false; return !(typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches); } catch (_) { return false; } };
  const FX_MS = { in: 240, move: 260, open: 220, flash: 700 };
  function fx(key, kind, extra) { if (!fxOn()) return; ui.fx[key] = Object.assign({ kind, t: Date.now(), d: FX_MS[kind] || 240 }, extra || {}); }
  const fxAttr = key => { const f = ui.fx[key]; return f && Date.now() - f.t < f.d ? ` data-atfx="${esc(key)}"` : ''; };
  let fxQ = 0;
  function playFx() {
    fxQ = 0; const now = Date.now();
    for (const [key, f] of Object.entries(ui.fx)) if (now - f.t >= f.d) delete ui.fx[key];
    if (typeof document === 'undefined') return;
    for (const el of document.querySelectorAll('[data-atfx]')) {
      const f = ui.fx[el.getAttribute('data-atfx')]; if (!f || typeof el.animate !== 'function') continue;
      let kf;
      if (f.kind === 'move') { const c = el.offsetWidth / Math.max(1, f.w || 1); kf = [{ transform: `translate(${f.dx * c}px,${f.dy * c}px)` }, { transform: 'translate(0,0)' }]; }
      else if (f.kind === 'open') kf = [{ opacity: 0, transform: 'translateY(-6px)' }, { opacity: 1, transform: 'none' }];
      else if (f.kind === 'flash') kf = [{ backgroundColor: 'rgba(110,168,255,.28)' }, { backgroundColor: 'rgba(110,168,255,0)' }];
      else kf = [{ opacity: 0, transform: 'scale(.82)' }, { opacity: 1, transform: 'none' }];
      try { const an = el.animate(kf, { duration: f.d, easing: 'cubic-bezier(.16,1,.3,1)', fill: 'backwards' }); an.currentTime = Math.min(f.d, now - f.t); } catch (_) { }
    }
  }
  function schedFx() { if (fxQ || !Object.keys(ui.fx).length) return; fxQ = 1; (typeof requestAnimationFrame === 'function' ? requestAnimationFrame : f => setTimeout(f, 0))(playFx); }

  /* ---------- 사진(계획 3) ---------- */
  // 게임(AppleTree 클라)이 그린 아이콘. 키 = 겉모습(뿌리 tpl + 칸에 꽂힌 부품, 격자 안 물건·탄 제외) — 서버 해시와 같은 규칙.
  // 그릴 때 보이는 것만 300ms 묶어서 묻고, 그리는 중인 것이 있으면 탭이 열려 있는 동안 3초마다 다시 묻는다.
  ui.icons = {}; ui.photo = { on: true, client: false, queue: 0, loaded: false };
  const wantQ = new Map(); let wantT = 0, pollT = 0;
  function iconKey(items) {
    if (!Array.isArray(items) || !items.length || items.some(i => !i || !i._id || !i._tpl)) return '';
    const ids = new Set(items.map(i => i._id)), roots = items.filter(i => !ids.has(i.parentId));
    if (roots.length !== 1) return '';
    const kids = {};
    for (const i of items) if (i !== roots[0] && i.location == null) (kids[i.parentId] = kids[i.parentId] || []).push(i);
    const of = (o, d) => { const s = String(o._tpl).toLowerCase(), ch = d < 32 ? kids[o._id] || [] : []; return ch.length ? s + '(' + ch.map(c => (c.slotId || '') + '=' + of(c, d + 1)).sort().join(',') + ')' : s; };
    return of(roots[0], 0);
  }
  const one = tpl => [{ _id: 'r', _tpl: tpl }];
  // req = 서버에 묻는 모양: 아이템은 {items}, 옷은 {cloth: id}
  function photoKeyed(k, req) {
    if (!ui.photo.on || !k) return null;
    let st = ui.icons[k];
    if (!st) { st = ui.icons[k] = { state: 'asking', req }; wantQ.set(k, req); clearTimeout(wantT); wantT = setTimeout(() => flushWant(false), 300); }
    // 게임이 붙어 있으면 0.5초마다(부착물을 바꾸면 1~2초 안에 사진이 나오게, 12-15), 없으면 15초마다
    else if ((st.state === 'queued' || st.redo) && !pollT) pollT = setTimeout(() => { pollT = 0; if (isOpen() && !(typeof document !== 'undefined' && document.hidden)) flushWant(true); }, ui.photo.client ? 500 : 15000);
    return st;
  }
  // 서버 답(icons/settings·want)에서 사진 상태를 옮겨 담는다
  function takePhoto(r) {
    const p = ui.photo;
    Object.assign(p, { on: r.photos !== false, client: !!r.client, queue: +r.queue || 0, drawn: r.drawn != null ? +r.drawn : p.drawn });
    if (r.format === 'jpg' || r.format === 'png') p.format = r.format;
    if (r.autoPrebuild != null) p.autoPrebuild = !!r.autoPrebuild;
    if (r.clearOnStart != null) p.clearOnStart = !!r.clearOnStart;
    if (r.files != null) { p.files = +r.files || 0; p.bytes = +r.bytes || 0; }
    if (r.prebuild && typeof r.prebuild === 'object') p.prebuild = { total: +r.prebuild.total || 0, done: +r.prebuild.done || 0, failed: +r.prebuild.failed || 0, state: String(r.prebuild.state || 'idle') };
  }
  const photoState = items => photoKeyed(iconKey(items), { items });
  const clothState = id => /^[0-9a-f]{24}$/.test(String(id || '')) ? photoKeyed('cloth:' + id, { cloth: id }) : null;
  function photo(items, cls) { return photoHtml(photoState(items), cls); }
  // 사진 파일 이름: 서버가 준 f(<해시>.jpg|png), 없으면 옛 서버처럼 <해시>.png
  const photoFile = (hash, f) => /^[0-9a-f]{16}\.(jpg|png)$/.test(String(f || '')) ? f : `${hash}.png`;
  function photoImg(hash, f, v, cls, title) {
    const u = `addon/appletree/icons/${esc(photoFile(hash, f))}?v=${+v || 0}`;
    return `<img class="at-ph ${cls || ''}" src="/health/gravity/${u}" onerror="this.onerror=null;this.src='${u}'" alt=""${title ? ` title="${esc(title)}"` : ''} loading="lazy" decoding="async">`;
  }
  function photoHtml(st, cls) {
    if (!st) return '';
    if (st.state === 'ready') return photoImg(st.hash, st.f, st.v, cls);
    // 조립 사진이 아직 없고 게임이 꺼져 있으면 기본(부품 없는) 사진으로 대신 — 게임이 켜져 있으면 곧 그려지므로 기다림 칸
    const b = st.base;
    if (!ui.photo.client && b && b.state === 'ready') return photoImg(b.hash, b.f, 0, cls, tr(T('기본 사진 — 게임을 켜면 조립 사진으로 바뀝니다', 'Base picture — turns into the assembled one when the game is running')));
    return st.state === 'asking' || (st.state === 'queued' && ui.photo.client) ? `<span class="at-ph ${cls || ''} wait" aria-hidden="true"></span>` : '';
  }
  async function flushWant(poll) {
    const trees = [...wantQ.entries()].map(([k, req]) => Object.assign({ k }, req));
    wantQ.clear();
    if (poll) for (const [k, v] of Object.entries(ui.icons)) if ((v.state === 'queued' || v.redo) && !trees.some(t => t.k === k)) trees.push(Object.assign({ k }, v.req));
    if (!trees.length) return;
    // 12-14 인게임: 넓게 고르기 카드가 많으면 키가 200개를 넘음 — 서버 한도(200)에 맞춰 나눠 묻는다(넘친 것이 '묻는 중'에 남아 빈 카드)
    for (let i = 0; i < trees.length; i += 200) {
      const part = trees.slice(i, i + 200), r = await apiQuiet('icons/want', { trees: part });
      if (!r || r.error || !r.map) { for (const t of trees.slice(i)) if (ui.icons[t.k] && ui.icons[t.k].state === 'asking') ui.icons[t.k] = { state: 'err', req: ui.icons[t.k].req }; break; }
      takePhoto(r);
      // 답에 없는 키(서버가 건너뜀)는 '묻는 중'에 두지 않는다 — 빈 카드로 영원히 기다리게 됨(12-14)
      for (const t of part) { const m = r.map[t.k]; if (m) ui.icons[t.k] = Object.assign({ req: ui.icons[t.k] ? ui.icons[t.k].req : null }, m); else if (ui.icons[t.k] && ui.icons[t.k].state === 'asking') ui.icons[t.k] = { state: 'err', req: ui.icons[t.k].req }; }
    }
    if (isOpen()) H.rerender();
  }
  async function loadPhotoSettings() {
    if (ui.photo.loaded) return; ui.photo.loaded = true;
    const r = await apiQuiet('icons/settings');
    if (r && !r.error) { takePhoto(r); if (isOpen()) H.rerender(); }
  }
  // 설정 다시 읽기(진행·용량) — 조용한 주소
  async function refreshPhoto() { const r = await apiQuiet('icons/settings'); if (r && !r.error) { takePhoto(r); if (isOpen()) H.rerender(); } return r; }
  async function photoAct(arg, hash) {
    if (arg === 'toggle') {
      const on = !ui.photo.on, r = await api('icons/settings', { photos: on });
      if (!r || r.error) return H.toast(tr(T('바꾸지 못했습니다', 'Could not change it')));
      ui.photo.on = on; ui.icons = {};
    } else if (arg === 'redo' || arg === 'redoall') {
      const r = await api('icons/redo', arg === 'redo' ? { hash } : { all: true });
      if (!r || r.error) return H.toast(tr(T('다시 그리기를 요청하지 못했습니다', 'Could not ask for a redraw')));
      if (arg === 'redo') { for (const [k, v] of Object.entries(ui.icons)) if (v.hash === hash) delete ui.icons[k]; } else ui.icons = {};
      H.toast(tr(T('게임이 메인 메뉴에 있으면 다시 그립니다. 그때까지 지금 사진이 그대로 보입니다', 'The game redraws it while it is at the main menu. The current picture stays until then')));
    } else if (arg === 'fmt') {
      if (hash !== 'jpg' && hash !== 'png' || hash === ui.photo.format) return;
      const r = await api('icons/settings', { format: hash });
      if (!r || r.error) return H.toast(tr(T('바꾸지 못했습니다', 'Could not change it')));
      ui.photo.format = hash; ui.icons = {};
      H.toast(tr(T('새 형식은 게임이 메인 메뉴에 있을 때 바꿔 그립니다. 그때까지 지금 사진이 그대로 보입니다', 'The game redraws in the new format while it is at the main menu. The current pictures stay until then')));
      openProg();
    } else if (arg === 'auto' || arg === 'clearstart') {
      const key = arg === 'auto' ? 'autoPrebuild' : 'clearOnStart', on = !ui.photo[key];
      const r = await api('icons/settings', { [key]: on });
      if (!r || r.error) return H.toast(tr(T('바꾸지 못했습니다', 'Could not change it')));
      ui.photo[key] = on;
    } else if (arg === 'rebuild') {
      if (!ui.photo.client) return H.toast(tr(T('게임을 메인 메뉴에 두면 누를 수 있습니다', 'Keep the game at the main menu first')));
      const r = await api('icons/rebuild', {});
      if (!r || r.error) return H.toast(r && r.error ? String(r.error) : tr(T('다시 만들기를 요청하지 못했습니다', 'Could not ask for a rebuild')));
      ui.icons = {}; openProg();
    } else if (arg === 'progopen') { openProg(); return;
    } else if (arg === 'progclose') { closeProg();
    } else if (arg === 'clear') { ui.photo.confirm = true; ui.photo.clearOff = false;
    } else if (arg === 'clearno') { ui.photo.confirm = false;
    } else if (arg === 'clearyes') {
      const off = !!ui.photo.clearOff, r = await api('icons/clear', { photosOff: off });
      ui.photo.confirm = false;
      if (!r || r.error) { if (isOpen()) H.rerender(); return H.toast(tr(T('비우지 못했습니다', 'Could not clear them'))); }
      ui.icons = {}; if (off) ui.photo.on = false;
      H.toast(fmt(tr(T('사진 {n}장을 지웠습니다', 'Deleted {n} pictures')), { n: (+r.removed || 0).toLocaleString('en-US') }));
      await refreshPhoto();
    }
    if (isOpen()) H.rerender();
  }

  /* ---------- 그리기 ---------- */
  const btn =(act, label, cls = '', extra = '') => `<button class="at-btn ${cls}" data-at="${esc(act)}"${extra}>${label}</button>`;
  const slotVal = (s, k) => (s && s.slots ? s.slots[k] : undefined);
  const modeOf = v => (v === 'empty' ? 'empty' : v && typeof v === 'object' && Array.isArray(v.items) && v.items.length ? 'fixed' : 'gravity');
  const MODE = { fixed: T('고정', 'Fixed'), empty: T('비움', 'Empty'), gravity: T('Gravity', 'Gravity') };

  function badge(id) {
    const c = ui.checks[id]; if (!c) return '';
    if (c.problems.includes('notready')) return '';
    if (c.problems.length) return `<span class="at-chip warn">${esc(fmt(tr(T('문제 {n}', '{n} issue(s)')), { n: c.problems.length }))}</span>`;
    const wrong = c.notes.filter(n => n.startsWith('grid:')).length, parts = c.notes.length - wrong;
    if (wrong) return `<span class="at-chip warn">${esc(fmt(tr(T('못 들어가는 물건 {n}', '{n} item(s) not allowed')), { n: wrong }))}</span>`;
    if (parts) return `<span class="at-chip">${esc(fmt(tr(T('빠지는 부품 {n}', '{n} part(s) dropped')), { n: parts }))}</span>`;
    return `<span class="at-chip ok">${esc(tr(T('검사 통과', 'Checked')))}</span>`;
  }

  function badgeBtn(id) {
    const c = ui.checks[id];
    if (c && c.problems.length && !c.problems.includes('notready'))
      return `<button class="at-chip warn at-chipbtn" data-at="fixask" title="${esc(tr(T('눌러서 자동으로 맞추기', 'Click to fix automatically')))}">${esc(fmt(tr(T('문제 {n} · 고치기', '{n} issue(s) · fix')), { n: c.problems.length }))}</button>`;
    return badge(id);
  }

  /* ---------- 세트 배치 상자(4차 후기 6번): 봇 × 티어 표 — 칸을 눌러 켜고 끔. 따로 정하지 않은 티어는 "모든 티어"를 따름(흐린 표시) ---------- */
  const hasIn = (id, r, t) => { const p = placeOf(r, t); return !!p && (p.sets || []).some(e => e && e.id === id); };
  // 그 봇·티어에서 실제로 이 세트를 쓰는지: 따로 정한 티어는 그 줄, 아니면 모든 티어 줄
  const effOn = (id, r, t) => t === 'any' || placeOf(r, t) ? hasIn(id, r, t) : hasIn(id, r, 'any');
  function placeBox(s) {
    const tiers = TIER_KEYS;
    const head = `<tr><th scope="col" class="at-pm-bot">${esc(tr(T('봇', 'Bot')))}</th>${tiers.map(t => `<th scope="col" class="${t === 'any' ? 'at-pm-any' : ''}"><button class="at-pm-col" data-at="pcol|${t}" title="${esc(fmt(tr(T('{t} 열 전체 켜기·끄기', 'Toggle the whole {t} column')), { t: tierLabel(t) }))}">${esc(tierLabel(t))}</button></th>`).join('')}</tr>`;
    const cell = (r, t) => {
      const own = t === 'any' || !!placeOf(r, t), on = effOn(s.id, r, t), st = on ? (own ? 'on' : 'follow') : 'off';
      const lab = `${roleLabel(r)} · ${tierLabel(t)} — ${tr(st === 'on' ? T('씀', 'used') : st === 'follow' ? T('모든 티어를 따라 씀', 'used via All tiers') : T('안 씀', 'not used'))}`;
      return `<td class="${t === 'any' ? 'at-pm-any' : ''}"><button class="at-pm-c ${st}" data-at="pcell|${esc(r)}|${t}" aria-pressed="${on}" aria-label="${esc(lab)}" title="${esc(lab)}"><i aria-hidden="true"></i></button></td>`;
    };
    const body = roleGroups().map((g, gi) => {
      const n = g.ids.filter(r => tiers.some(t => effOn(s.id, r, t))).length;
      const gOpen = sOpen('pm' + gi);
      return `<tbody><tr class="at-pm-g"><th colspan="${tiers.length + 1}" scope="rowgroup"><button class="at-pm-fold" data-at="sbox|pm${gi}" aria-expanded="${gOpen}" aria-label="${esc(fmt(tr(T('{g} 접기·펼치기', 'Fold or unfold {g}')), { g: tr(g.name) }))}"><i class="at-chev" aria-hidden="true"></i></button><button class="at-pm-gb" data-at="pgrp|${gi}">${esc(tr(g.name))}</button><span class="at-muted at-num">${n}/${g.ids.length}</span></th></tr>`
        + (gOpen ? '' : '</tbody>') + (!gOpen ? '' : g.ids.map(r => `<tr><th scope="row"><button class="at-pm-row" data-at="prow|${esc(r)}" title="${esc(fmt(tr(T('{r} 줄 전체 켜기·끄기', 'Toggle every tier for {r}')), { r: roleLabel(r) }))}">${esc(roleLabel(r))}</button></th>${tiers.map(t => cell(r, t)).join('')}</tr>`).join('') + '</tbody>');
    }).join('');
    const u = usesOf(s.id);
    return `<div class="at-placebox" role="group" aria-label="${esc(tr(T('세트 배치', 'Place set')))}"${fxAttr('pbox')}><div class="at-pb-h"><b>${esc(fmt(tr(T('세트 배치 — "{n}"을(를) 쓸 봇', 'Place set — bots that wear "{n}"')), { n: sName(s) }))}</b><span class="at-sp"></span>${btn('placebox', esc(tr(T('닫기', 'Close'))), 'link')}</div>
      <p class="at-pb-now">${u.length ? esc(fmt(tr(T('지금 쓰는 곳 {n}곳: {w}', 'Used in {n} place(s): {w}')), { n: u.length, w: u.map(x => roleLabel(x.r) + ' ' + tierLabel(x.t)).join(', ') })) : esc(tr(T('아직 어느 봇에도 배치하지 않았습니다', 'Not placed on any bot yet')))}</p>
      <p class="at-hint">${esc(tr(T('칸을 누르면 그 봇·티어에 이 세트를 값 100으로 넣거나 뺍니다. "모든 티어" 열은 따로 정하지 않은 티어 전체에 쓰입니다(흐린 칸 = 모든 티어를 따름). 봇 이름·티어 머리를 누르면 줄·열 전체. 확률·값은 배치 탭에서 바꿉니다.', 'Click a cell to add or remove this set (value 100) for that bot and tier. The "All tiers" column covers every tier you did not set on its own (faded cell = follows All tiers). Click a bot name or tier header for the whole row or column. Change chances and values in Placement.')))}</p>
      <div class="at-pm-wrap"><table class="at-pm">${'<thead>' + head + '</thead>'}${body}</table></div></div>`;
  }
  // 한 칸 켜기·끄기. 따로 안 정한 티어를 바꾸면 모든 티어 줄을 복사해 그 티어 줄을 만든 뒤 바꾼다(다른 세트 확률 유지).
  function placeCell(id, r, t, on) {
    if (t !== 'any' && !placeOf(r, t)) { const src = placeOf(r, 'any'), p = placeEditAt(r, t); if (src) { p.share = +src.share || 0; p.sets = JSON.parse(JSON.stringify((src.sets || []).filter(e => e && e.id))); } }
    const p = placeEditAt(r, t); p.sets = Array.isArray(p.sets) ? p.sets : [];
    if (on) { if (!p.sets.some(e => e && e.id === id)) p.sets.push({ id, w: 100 }); if (!(+p.share > 0)) p.share = 100; }
    else p.sets = p.sets.filter(e => e && e.id !== id);
  }
  // 여러 칸을 한꺼번에: 전부 켜져 있으면 끄고, 아니면 켠다. 끌 때 따로 정한 티어 줄만 고치고 새 줄은 만들지 않는다.
  function placeMany(id, cells) {
    const on = !cells.every(([r, t]) => effOn(id, r, t));
    for (const [r, t] of cells) { if (on ? effOn(id, r, t) : !(t === 'any' || placeOf(r, t))) continue; placeCell(id, r, t, on); }
    done();
  }

  /* ---------- 자동 고침(3차 후기 11·20번) ---------- */
  // 같이 못 입는 장비: 한쪽이 부품(헬멧에 달린 헤드셋 등)이면 그 부품만, 후보 줄이면 그 후보만, 둘 다 칸 맨 앞이면 진 쪽 칸을 Gravity로.
  // 칸끼리 남기는 순서: 헬멧 > 방탄복 > 마스크 > 헤드셋 > 안경 > 조끼 > 가방.
  // 없는·막힌·칸에 안 맞는 아이템은 그 칸을 Gravity로(부품이면 그 부품만 뺌). 필수 자리 빈 것은 첫 후보로 채움.
  const FIX_KEEP = ['Headwear', 'ArmorVest', 'FaceCover', 'Earpiece', 'Eyewear', 'TacticalVest', 'Backpack', 'ArmBand', 'Holster', 'Scabbard'];
  function autoFix(id) {
    const c = ui.checks[id], e = edit().sets.find(x => x && x.id === id); if (!c || !e) return 0;
    e.slots = e.slots || {};
    const rank = k => { const i = FIX_KEEP.indexOf(k); return i < 0 ? 99 : i; };
    // tpl이 세트 어디에 있는지(4차 후기 1번 — 헬멧에 달린 헤드셋 같은 부품, 후보 줄까지): 칸·후보 번호(-1 = 맨 앞)·뿌리인지·아이템 id
    const locs = tpl => { const out = [];
      for (const k of Object.keys(e.slots)) { const v = e.slots[k]; if (modeOf(v) !== 'fixed') continue;
        const lists = [[-1, v.items]].concat((Array.isArray(v.alt) ? v.alt : []).map((o, i) => [i, (o && Array.isArray(o.items)) ? o.items : []]));
        for (const [alt, items] of lists) for (const it of items) if (it && it._tpl === tpl) out.push({ k, alt, root: !it.parentId, id: it._id }); }
      return out; };
    // 빼는 값: 부품 0 < 후보 1 < 칸 맨 앞 2(남기는 순서가 앞일수록 비쌈) — 싼 쪽을 뺀다
    const cost = l => !l.root ? 0 : l.alt >= 0 ? 1 : 2 + (100 - rank(l.k)) / 1000;
    const drop = l => { const v = e.slots[l.k]; if (modeOf(v) !== 'fixed') return false;
      if (l.alt >= 0) { const o = Array.isArray(v.alt) && v.alt[l.alt]; if (!o) return false;
        if (l.root) v.alt.splice(l.alt, 1); else o.items = dropTree(o.items, l.id);
        if (!v.alt.length) { delete v.alt; delete v.w; } return true; }
      if (!l.root) { v.items = dropTree(v.items, l.id); return true; }
      if (Array.isArray(v.alt) && v.alt.length) { altInto(v, v.alt.shift()); if (!v.alt.length) { delete v.alt; delete v.w; } return true; }
      delete e.slots[l.k]; return true; };
    // 한 tpl을 세트에서 모두 뺀다: 뒤 후보부터, 같은 줄이면 부품 먼저(번호·뿌리가 밀리지 않게)
    const dropAll = tpl => { let m = 0; for (const l of locs(tpl).sort((x, y) => y.alt - x.alt || (+x.root) - (+y.root))) if (drop(l)) m++; return m; };
    let n = 0;
    for (const p of c.problems) {
      const [k, a, b] = String(p).split(':');
      if (k === 'clash') {
        const la = locs(a), lb = locs(b); if (!la.length || !lb.length || a === b) continue;
        const ca = Math.max(...la.map(cost)), cb = Math.max(...lb.map(cost));
        if (ca <= cb ? dropAll(a) : dropAll(b)) n++;
      }
      else if ((k === 'missing' || k === 'blocked' || k === 'slot') && dropAll(a)) n++;
    }
    for (const k of Object.keys(e.slots)) { const v = e.slots[k]; if (modeOf(v) !== 'fixed') continue; for (const it of v.items.slice()) { const info = ui.slotInfo[it._tpl]; if (info && info.slots.some(sl => sl.required && (sl.candidates || []).length && !v.items.some(x => x.parentId === it._id && x.slotId === sl.name))) { fillRequired(id, k, it._id); n++; } } }
    return n;
  }

  // 맨 위 투명 상자: 전체 스위치 두 개(탭과 따로, 늘 보임)
  function topBox() {
    const a = peek();
    // APBS가 봇 장비를 맡으면 세트를 입히지 않는다(서버 규칙과 같음). 세트 편집·저장은 그대로.
    const lock = typeof H.gearLocked === 'function' && H.gearLocked() ? `<div class="at-note warn at-lock" role="status">${esc(tr(T('APBS가 설치되어 있어 AppleTree 세트는 봇에게 입혀지지 않습니다. 세트는 그대로 저장되고, APBS를 빼면 다시 입습니다.', 'APBS is installed, so bots do not wear AppleTree sets. Your sets stay saved and work again once APBS is removed.')))}</div>` : '';
    const sw = (act, on, label, hint) => `<div class="at-topsw"><label class="at-switch"><button class="at-tog${on ? ' on' : ''}" data-at="${act}" role="switch" aria-checked="${on ? 'true' : 'false'}"><i></i></button><span>${esc(tr(label))}</span></label><p class="at-hint">${esc(tr(hint))}</p></div>`;
    return `${lock}<div class="at-topbox">${sw('on', !!a.on, T('AppleTree 세트 사용', 'Use AppleTree sets'), T('끄면 모든 봇이 Gravity 봇별 장비대로 조립됩니다.', 'Off: every bot is built from the Gravity per-bot gear tables.'))}
      ${sw('clashok', !!a.allowClash, T('같이 못 입는 장비 허용', 'Allow gear that clashes'), T('끄면 게임에서 같이 못 입는 장비(판 든 조끼+방탄복, 헬멧+마스크 등)가 든 세트는 쓰지 않습니다. 다른 모드로 같이 입기를 풀었을 때만 켜세요.', 'Off: sets with gear the game will not wear together (plate rig + body armor, helmet + mask…) are skipped. Turn on only if another mod lets you wear them together.'))}</div>`;
  }
  function tabs() {
    return `<div class="at-tabrow"><div class="at-tabs" role="tablist">${TABS.map(([k, l]) => `<button role="tab" data-at="tab|${k}" aria-selected="${ui.tab === k}">${esc(tr(l))}</button>`).join('')}</div>
      <button class="at-help" data-at="tour" title="${esc(tr(T('AppleTree 안내 보기', 'Show the AppleTree guide')))}" aria-label="${esc(tr(T('AppleTree 안내 보기', 'Show the AppleTree guide')))}">?</button></div>`;
  }

  /* ---------- 배치: 세트 가중치는 0~100, 서로 깎이지 않음. 실제 확률 = w / 합 ---------- */
  // 12-14 후기: Gravity '저장 안 한 변경' 띠(위에 붙음)가 따라 내려오는 오른쪽 칸 윗부분을 가림 → 띠 높이를 --at-sb로 알려 칸을 그만큼 내린다
  try { const sb = document.getElementById('savebar');
    if (sb && !window.__atSbWatch && window.ResizeObserver) { window.__atSbWatch = true;
      const upd = () => document.documentElement.style.setProperty('--at-sb', (sb.hidden || sb.classList.contains('sb-out') ? 0 : sb.offsetHeight) + 'px');
      new ResizeObserver(upd).observe(sb); new MutationObserver(upd).observe(sb, { attributes: true, attributeFilter: ['hidden', 'class'] }); upd(); } } catch (_) { }
  const TIER_KEYS = ['any', '0', '1', '2', '3', '4', '5', '6'];
  const tierLabel = k => k === 'any' ? tr(T('모든 티어', 'All tiers')) : 'T' + (+k + 1);
  const roleLabel = id => { const r = (H.roles || []).find(x => x.id === id); return r ? tr(r.name) : id; };
  const wOf = x => { const w = x && x.w != null ? +x.w : 1; return isFinite(w) && w >= 0 ? w : 1; };
  const realPct = (list, i) => { const t = list.reduce((a, x) => a + wOf(x), 0); return t > 0 ? Math.round(wOf(list[i]) * 100 / t) : 0; };
  const slider = (key, w, label, real) => `<input class="at-w" type="range" min="0" max="100" step="1" value="${Math.round(Math.min(100, w))}" data-at-in="${esc(key)}" aria-label="${esc(label)}"><b class="at-num at-pct" data-at-pct="${esc(key)}">${Math.round(Math.min(100, w))}</b><span class="at-real at-num" title="${esc(tr(T('실제로 뽑힐 확률(값 ÷ 이 줄 합)', 'Actual chance (value ÷ total of this row)')))}">${esc(fmt(tr(T('실제 {n}%', 'real {n}%')), { n: real }))}</span>`;
  const placeOf = (r, t) => ((peek().place || {})[r] || {})[t] || null;
  function placeEditAt(r, t) { const a = edit(); const x = a.place[r] || (a.place[r] = {}); return x[t] || (x[t] = { share: 0, sets: [] }); }
  // 봇 묶음: Gravity가 준 묶음(봇별 장비와 같음), 없으면 id로 나눔
  function roleGroups() {
    if (Array.isArray(H.roleGroups) && H.roleGroups.length) return H.roleGroups;
    const ids = (H.roles || []).map(r => r.id), g = [[T('PMC', 'PMC'), /^(usec|bear)$/], [T('스캐브', 'Scavs'), /^(scav|marksman|pscav)$/], [T('군즈', 'Goons'), /^boss_(knight|bigpipe|birdeye)$/],
      [T('보스', 'Bosses'), /^boss_/], [T('호위', 'Followers'), /^f_(?!zryachiy)/], [T('컬티스트', 'Cultists'), /^(cult_|f_zryachiy)/], [T('특수', 'Special'), /^(raider|rogue|bloodhound)$/], [T('팩션', 'Factions'), /./]];
    const left = new Set(ids);
    return g.map(([name, rx]) => { const l = [...left].filter(id => rx.test(id)); l.forEach(id => left.delete(id)); return { name, ids: l }; }).filter(x => x.ids.length);
  }
  const usedRole = r => Object.values((peek().place || {})[r] || {}).some(p => p && ((+p.share || 0) > 0 || (Array.isArray(p.sets) && p.sets.length)));
  function placeTab() {
    const bots = roleGroups().map(g => `<div class="at-botg"><span class="at-sub-h">${esc(tr(g.name))}</span><div class="at-chips">${g.ids.map(id => `<button class="at-bot${usedRole(id) ? ' used' : ''}" data-at="role|${esc(id)}" aria-pressed="${ui.role === id}">${esc(roleLabel(id))}</button>`).join('')}</div></div>`).join('');
    const anyP = placeOf(ui.role, 'any');
    const row = t => {
      const p = placeOf(ui.role, t), own = t === 'any' || !!p;
      const label = `<span class="at-tl">${esc(tierLabel(t))}</span>`;
      if (!own) {
        const n = anyP && Array.isArray(anyP.sets) ? anyP.sets.length : 0;
        return `<div class="at-trow follow">${label}<span class="at-muted">${esc(fmt(tr(T('모든 티어를 따름 — 입을 확률 {s}%, 세트 {n}개', 'Follows All tiers — wear chance {s}%, {n} set(s)')), { s: anyP ? +anyP.share || 0 : 0, n }))}</span>${btn('own|' + t, esc(tr(T('이 티어만 따로 정하기', 'Set this tier on its own'))), 'link')}</div>`;
      }
      const list = ((p && p.sets) || []).filter(e => e && e.id);
      const chips = list.map((e, i) => { const s = sets().find(x => x.id === e.id), nm = s ? sName(s) : e.id;
        return `<div class="at-pchip${s ? '' : ' gone'}"><b title="${esc(nm)}">${esc(nm)}</b>${slider('pw|' + t + '|' + e.id, wOf(e), fmt(tr(T('{n} 값', '{n} value')), { n: nm }), realPct(list, i))}<button class="at-x" data-at="punuse|${t}|${esc(e.id)}" aria-label="${esc(tr(T('빼기', 'Remove')))}">${XSVG}</button></div>`; }).join('');
      const share = p ? +p.share || 0 : 0;
      return `<div class="at-trow">${label}<div class="at-tbody">
        <label class="at-field at-share">${esc(tr(T('세트를 입을 확률', 'Chance to wear a set')))}<input type="range" min="0" max="100" step="5" value="${share}" data-at-in="share|${t}"><b class="at-num" data-at-share="${t}">${share}%</b></label>
        ${chips ? `<div class="at-pchips">${chips}</div>` : `<p class="at-muted">${esc(tr(T('세트 없음 — 세트를 넣어야 이 확률이 쓰입니다', 'No sets — add sets for this chance to matter')))}</p>`}
        <div class="at-trow-acts">${btn('padd|' + t, esc(tr(T('세트 넣기', 'Add sets'))))}${t !== 'any' ? btn('unown|' + t, esc(tr(T('모든 티어로 되돌리기', 'Back to All tiers'))), 'link') : ''}</div></div></div>`;
    };
    const ownN = TIER_KEYS.slice(1).filter(t => placeOf(ui.role, t)).length;
    // 12-14 후기: 따로 정한 티어가 있으면 줄마다 따로 움직이지 않도록 "한 번에 조정"(입을 확률·세트 값을 모든 줄에)
    const ownRows = TIER_KEYS.filter(t => placeOf(ui.role, t)), same = l => l.length && l.every(x => x === l[0]) ? l[0] : null;
    const allBox = () => {
      const shares = ownRows.map(t => +placeOf(ui.role, t).share || 0), sv = same(shares);
      const ids = []; for (const t of ownRows) for (const e of placeOf(ui.role, t).sets || []) if (e && e.id && !ids.includes(e.id)) ids.push(e.id);
      const mixed = esc(tr(T('제각각', 'mixed')));
      const one = (key, label, ws) => { const v = same(ws); return `<div class="at-allrow"><b class="at-allname" title="${esc(label)}">${esc(label)}</b><input type="range" min="0" max="100" step="${key === 'allshare' ? 5 : 1}" value="${v == null ? Math.round(ws.reduce((a, b) => a + b, 0) / ws.length) : v}" data-at-in="${esc(key)}" aria-label="${esc(label)}"><b class="at-num" data-at-all="${esc(key)}">${v == null ? mixed : v + (key === 'allshare' ? '%' : '')}</b></div>`; };
      const setRows = ids.map(id => { const s = sets().find(x => x.id === id);
        return one('allpw|' + id, s ? sName(s) : id, ownRows.map(t => (placeOf(ui.role, t).sets || []).find(e => e && e.id === id)).filter(Boolean).map(wOf)); }).join('');
      return `<div class="at-allbox"><div class="at-allhead">${esc(fmt(tr(T('한 번에 조정 — 모든 티어 줄과 따로 정한 티어 {n}개에 같은 값', 'All rows at once — the same value for All tiers and {n} tier(s) set on their own')), { n: ownN }))}</div>
        ${one('allshare', tr(T('세트를 입을 확률', 'Chance to wear a set')), shares)}${setRows}</div>`;
    };
    return `<section class="at-panel at-place"><header>${esc(tr(T('봇', 'Bot')))}</header><div class="at-bots">${bots}</div></section>
      <section class="at-panel at-place"><header>${esc(fmt(tr(T('{r} — 티어별 배치', '{r} — placement per tier')), { r: roleLabel(ui.role) }))}<span class="at-sp"></span>${btn('panel|copy', esc(tr(T('배치 복사', 'Copy placement'))), 'link')}</header>
      <p class="at-hint">${esc(tr(T('따로 정한 티어는 그 티어 값만 쓰고, 나머지 티어는 "모든 티어" 줄을 따릅니다. 세트 값은 0~100으로 서로 깎이지 않으며, "실제 %"가 봇이 그 세트를 고를 확률입니다.', 'A tier you set on its own uses only its own row; the other tiers follow the "All tiers" row. Set values run 0–100 and do not pull each other down; "real %" is the chance a bot picks that set.')))}${ownN ? ' ' + esc(fmt(tr(T('(따로 정한 티어 {n}개)', '({n} tier(s) set on their own)')), { n: ownN })) : ''}</p>
      ${ownN ? allBox() : ''}<div class="at-ttable">${TIER_KEYS.map(row).join('')}</div></section>`;
  }
  // 줄에 세트 넣기: 세트·그룹 카드(여러 개 고르기). 새로 넣는 세트 값 100.
  function addToRow(t) {
    const inRow = id => { const p = placeOf(ui.role, t); return !!p && (p.sets || []).some(e => e && e.id === id); };
    openPicker({ title: fmt(tr(T('{r} · {t}에 세트 넣기', 'Add sets to {r} · {t}')), { r: roleLabel(ui.role), t: tierLabel(t) }), multi: true, noMeta: true, grouped: true,
      list: () => sets().map(s => ({ id: s.id, ko: sName(s), en: sName(s) })),
      isSel: id => id.startsWith('g:') ? setsIn(id.slice(2)).length > 0 && setsIn(id.slice(2)).every(s => inRow(s.id)) : inRow(id),
      photoOf: () => '',
      onPick: id => {
        const p = placeEditAt(ui.role, t); p.sets = Array.isArray(p.sets) ? p.sets : [];
        const ids = id.startsWith('g:') ? setsIn(id.slice(2)).map(s => s.id) : [id];
        const allIn = ids.every(x => p.sets.some(e => e.id === x));
        if (allIn) p.sets = p.sets.filter(e => !ids.includes(e.id)); else for (const x of ids) if (!p.sets.some(e => e.id === x)) p.sets.push({ id: x, w: 100 });
        done();
      } });
  }

  /* ---------- 세트 그룹 ---------- */
  const NOGRP = '';
  const groupsOf = () => { const l = Array.isArray(peek().groups) ? peek().groups.filter(g => typeof g === 'string' && g) : []; for (const s of sets()) if (s && s.group && !l.includes(s.group)) l.push(s.group); return l; };
  const setsIn = g => sets().filter(s => (s.group || NOGRP) === g);
  // 세트가 쓰이는 봇·티어 [{r,t,real}] — real = 입을 확률 × 실제 고를 확률
  function usesOf(id) {
    const out = [];
    for (const [r, tiers] of Object.entries(peek().place || {})) for (const t of TIER_KEYS) {
      const p = (tiers || {})[t]; if (!p || !Array.isArray(p.sets)) continue;
      const list = p.sets.filter(e => e && e.id), i = list.findIndex(e => e.id === id); if (i < 0) continue;
      out.push({ r, t, share: +p.share || 0, pick: realPct(list, i), real: Math.round((+p.share || 0) * realPct(list, i) / 100) });
    }
    return out;
  }
  // 주 티어: 쓰는 곳마다 실제 확률(최소 1)을 티어별로 더해 가장 큰 것. 모든 티어 줄은 따로 셈.
  function tierDist(id) {
    const u = usesOf(id), w = {};
    for (const x of u) w[x.t] = (w[x.t] || 0) + Math.max(1, x.real);
    const top = Object.entries(w).sort((a, b) => b[1] - a[1])[0];
    return { u, w, top: top ? top[0] : null };
  }
  const whereLine = u => { const l = u.map(x => roleLabel(x.r) + ' ' + tierLabel(x.t)); return l.length > 3 ? l.slice(0, 3).join(', ') + ' ' + fmt(tr(T('외 {n}곳', '+{n} more')), { n: l.length - 3 }) : l.join(', '); };
  const topText = d => d.top ? fmt(tr(T('주로 {t}에 분포', 'Mostly {t}')), { t: tierLabel(d.top) }) : '';
  const setPhoto = (s, cls) => { for (const k of ['FirstPrimaryWeapon', 'ArmorVest', 'TacticalVest', 'Headwear', 'Backpack', 'Holster']) { const v = slotVal(s, k); if (modeOf(v) === 'fixed') return photo(v.items, cls); } return ''; };
  function setList() {
    const ss = sets(), f = ui.sf, q = f.q.trim().toLowerCase();
    // 탭을 처음 열면 아직 검사 안 한 세트를 한 번씩 검사(같이 못 입는 장비 등 "안 쓰이는 세트"를 바로 보이게)
    ui.checkAsked = ui.checkAsked || new Set();
    for (const s of ss) if (s && s.id && !ui.checks[s.id] && !ui.checkAsked.has(s.id)) { ui.checkAsked.add(s.id); queueCheck(s.id); }
    if (!ui.fold) ui.fold = lsGet('appletree.fold', {}) || {};
    if (!ui.align) ui.align = ['left', 'center', 'right'].includes(lsGet('appletree.align', 'left')) ? lsGet('appletree.align', 'left') : 'left';
    const sideOk = s => { const v = f.side; if (!v) return true;
      if (v.startsWith('r:')) return usesOf(s.id).some(u => u.r === v.slice(2));
      if (v.startsWith('g:')) { const g = roleGroups()[+v.slice(2)]; return !!g && usesOf(s.id).some(u => g.ids.includes(u.r)); }
      return (s.side || 'any') === v; };
    const ok = s => (!q || sName(s).toLowerCase().includes(q)) && sideOk(s)
      && (f.group === '' || (s.group || NOGRP) === (f.group === '-' ? NOGRP : f.group))
      && (!f.tier || usesOf(s.id).some(u => u.t === f.tier));
    const row = s => {
      const u = usesOf(s.id), src = s.source ? ' · ' + (String(s.source).startsWith('tag:') ? tr(T('게임 이름표', 'Game tag')) : String(s.source).startsWith('build:') ? tr(T('게임 빌드', 'Game build')) : String(s.source).startsWith('pack:') ? tr(T('다른 모드', 'Other mod')) + ' · ' + String(s.source).slice(5).split('/')[0] : '') : '';
      return `<li class="at-set${s.id === (cur() && cur().id) ? ' sel' : ''}" draggable="true" data-atset="${esc(s.id)}"${fxAttr('set:' + s.id)}><button class="at-set-main" data-at="sel|${esc(s.id)}"><b>${esc(sName(s))}</b><span class="at-meta">${esc(tr((SIDES.find(x => x[0] === s.side) || SIDES[0])[1]) + src)}</span>
        <span class="at-where${u.length ? '' : ' none'}">${esc(u.length ? fmt(tr(T('봇 {n}곳에 씀', 'Used in {n} place(s)')), { n: u.length }) : tr(T('아직 안 씀', 'Not used yet')))}</span>${badge(s.id)}</button></li>`;
    };
    const groups = groupsOf().concat([NOGRP]);
    const shownAny = ss.some(ok);
    const blocks = groups.map(g => {
      const l = setsIn(g).filter(ok); if (g === NOGRP && !l.length) return '';
      if (!l.length && (q || f.side || f.tier || f.group)) return '';
      const open = !ui.fold[g || '-'];
      const head = `<div class="at-grp" data-atgrp="${esc(g || '-')}"><button class="at-grp-h" data-at="fold|${esc(g || '-')}" aria-expanded="${open}"><i class="at-chev" aria-hidden="true"></i>${esc(g || tr(T('그룹 없음', 'No group')))}<span class="at-muted">${l.length}</span></button>${g ? `<button class="at-x" data-at="grpdel|${esc(g)}" title="${esc(tr(T('그룹 지우기(세트는 남음)', 'Delete group (sets stay)')))}" aria-label="${esc(tr(T('그룹 지우기', 'Delete group')))}">${XSVG}</button>` : ''}</div>`;
      return head + (open ? (l.length ? `<ul${fxAttr('grp:' + (g || '-'))}>${l.map(row).join('')}</ul>` : `<p class="at-muted at-grp-empty">${esc(tr(T('빈 그룹 — 세트 머리에서 그룹을 고르면 들어옵니다', 'Empty — pick this group in a set header')))}</p>`) : '');
    }).join('');
    const tiers = [['', T('모든 티어', 'Any tier')]].concat(['0', '1', '2', '3', '4', '5', '6'].map(t => [t, T('T' + (+t + 1), 'T' + (+t + 1))]));
    // 진영·봇: 세트 진영 + 쓰는 봇(묶음 전체·봇 하나), 묶음마다 머리줄로 나눔
    const sideSel = () => { const o = (v, l) => `<option value="${esc(v)}"${String(f.side) === v ? ' selected' : ''}>${esc(l)}</option>`;
      return `<select data-at-in="sf|side" aria-label="${esc(tr(T('진영·봇', 'Side or bot')))}">${o('', tr(T('모든 진영·봇', 'Any side or bot')))}<optgroup label="${esc(tr(T('세트 진영', 'Set side')))}">${SIDES.map(([v, l]) => o(v, tr(l))).join('')}</optgroup>`
        + roleGroups().map((g, gi) => `<optgroup label="${esc(fmt(tr(T('쓰는 봇 — {g}', 'Worn by — {g}')), { g: tr(g.name) }))}">${o('g:' + gi, fmt(tr(T('{g} 전체', 'All {g}')), { g: tr(g.name) }))}${g.ids.map(r => o('r:' + r, roleLabel(r))).join('')}</optgroup>`).join('') + '</select>'; };
    const sel = (key, opts) => `<select data-at-in="sf|${key}" aria-label="${esc(key)}">${opts.map(([v, l]) => `<option value="${esc(v)}"${String(f[key]) === v ? ' selected' : ''}>${esc(tr(l))}</option>`).join('')}</select>`;
    const filters = ss.length ? `<div class="at-sfilter"><input type="search" value="${esc(f.q)}" placeholder="${esc(tr(T('세트 찾기', 'Find a set')))}" data-at-in="sf|q" aria-label="${esc(tr(T('세트 찾기', 'Find a set')))}">
      ${sideSel()}${sel('tier', tiers)}${sel('group', [['', T('모든 그룹', 'All groups')]].concat(groupsOf().map(g => [g, T(g, g)])).concat([['-', T('그룹 없음', 'No group')]]))}</div>` : '';
    const adds = `<div class="at-addbox"><button class="at-grp-h" data-at="adds" aria-expanded="${ui.addsOpen || !ss.length}"><i class="at-chev" aria-hidden="true"></i>${esc(tr(T('세트 추가·가져오기', 'Add or import sets')))}</button>
      ${ui.addsOpen || !ss.length ? `<div class="at-adds"${fxAttr('adds')}>${btn('new', esc(tr(T('새 세트', 'New set'))))}${btn('newgrp', esc(tr(T('새 그룹', 'New group'))))}${btn('panel|import', esc(tr(T('게임에서 가져오기', 'Import from game'))))}${btn('panel|share', esc(tr(T('나눔 코드', 'Share code'))))}</div>` : ''}</div>`;
    return `<section class="at-panel at-sets al-${ui.align}"><header>${esc(tr(T('세트', 'Sets')))}<span class="at-muted">${ss.length}</span></header>${newGrpForm()}${filters}
      ${!ss.length ? `<p class="at-empty">${esc(tr(T('아직 세트가 없습니다. 게임에서 가져오거나 새로 만드세요.', 'No sets yet. Import from the game or make a new one.')))}</p>` : shownAny ? `<div class="at-glist">${blocks}</div><p class="at-hint at-dnd">${esc(tr(T('끌어서 순서·그룹 옮기기 · 장비 칸에 놓으면 그 칸의 후보로 추가 · 우클릭으로 메뉴', 'Drag to reorder or move between groups · drop on a gear slot to add it as a choice there · right-click for a menu')))}</p>` : `<p class="at-empty">${esc(tr(T('거르기에 맞는 세트가 없습니다', 'No set matches the filters')))}</p>`}
      ${adds}</section>`;
  }

  // 카드 아래 작은 사진 줄(4차 후기 5~8번): 방탄판(앞·뒤·옆) / 조끼·가방·주머니 안 물건 / 무기 부착물. 최대 6개 + "외 n개".
  const MINI_MAX = 6;
  const subTree = (items, it) => items.filter(c => c._id === it._id || c.parentId === it._id).map(c => c._id === it._id ? { _id: 'r', _tpl: c._tpl } : c);
  const miniPic = (items, lab, at) => { const it = items[0], ph = photo(items, 'mini');
    const inner = ph || `<span class="at-mini-n" aria-hidden="true">${esc(String(bname(it._tpl)).trim().slice(0, 2))}</span>`, t = esc((lab ? lab + ' · ' : '') + bname(it._tpl));
    return at ? `<button class="at-mini" data-at="${esc(at)}" title="${t}" aria-label="${t}">${inner}</button>` : `<span class="at-mini" title="${t}">${inner}</span>`; };
  // 작은 사진 모서리의 빼기 단추(2.0.8). 사진 단추와 나란히 둔다(버튼 안 버튼 금지). 키보드는 사진에 초점을 두고 Delete.
  // 탄창을 빼면 봇이 세트의 총 조립을 쓰지 못하고, 필수 자리를 비우면 총·헬멧이 제 구실을 못 하므로 그 둘은 이유만 보인다.
  const NO_X = { mag: T('탄창은 바꾸기만 됩니다 — 탄창이 없는 총은 봇이 쓰지 못합니다', 'The magazine can only be swapped — bots cannot use a gun without one'), req: T('필수 자리라 바꾸기만 됩니다', 'Required slot — it can only be swapped') };
  const withX = (pic, k, it, why) => { const t = esc(why ? tr(NO_X[why]) : fmt(tr(T('{n} 빼기', 'Remove {n}')), { n: bname(it._tpl) }));
    return `<span class="at-mw">${pic}<button class="at-mini-x${why ? ' off' : ''}" tabindex="-1" data-at="${why ? 'minixno|' + why : `minix|${k}|${esc(it._id)}`}"${why ? ' aria-disabled="true"' : ''} title="${t}" aria-label="${t}">${XSVG}</button></span>`; };
  // 카드 아래 미리보기(5차 후기): 종류마다 한 줄 [이름 | 사진들], 줄 사이 구분선. 누르면 그 자리 바꾸기(부착물·판) / 그 물건 고르기(안에 든 것).
  function miniRow(cap, pics, max, pre) {
    if (!pics.length) return '';
    const more = max ? pics.length - max : 0;
    return `<div class="at-mg"><small>${esc((pre ? pre + ' · ' : '') + (typeof cap === 'string' ? cap : tr(cap)))}</small><span class="at-mg-l">${(max ? pics.slice(0, max) : pics).join('')}${more > 0 ? `<small class="at-mini-more">${esc(fmt(tr(T('외 {n}개', '+{n}')), { n: more }))}</small>` : ''}</span></div>`;
  }
  const KIND_ORDER = ['mod_scope', 'mod_mount', 'mod_sight_rear', 'mod_sight_front', 'mod_tactical', 'mod_flashlight', 'mod_muzzle', 'mod_barrel', 'mod_gas_block', 'mod_handguard', 'mod_foregrip', 'mod_bipod', 'mod_launcher', 'mod_reciever', 'mod_charge', 'mod_pistol_grip', 'mod_pistolgrip', 'mod_stock', 'mod_trigger', 'mod_hammer', 'mod_catch', 'mod_magazine'];
  const kindKey = sid => { const l = String(sid || '').toLowerCase(), w = SLOT_WORDS.find(([q]) => l.startsWith(q)); return w ? w[0] : l.replace(/_?\d+$/, ''); };
  const kindName = kk => { const w = SLOT_WORDS.find(([q]) => q === kk); return w ? tr(w[1]) : kk; };
  function cardMinis(k, v, pre) {
    const items = v.items, root = items[0], kids = items.filter(it => it.parentId === root._id);
    const emptyPic = it => { const many = (it.n || 1) > 1, t = esc(fmt(tr(many ? T('빈 자리 {n}곳 · {s} — 눌러서 넣기', '{n} empty slots · {s} — click to add') : T('빈 자리 · {s} — 눌러서 넣기', 'Empty slot · {s} — click to add')), { s: slotLabel(it.slotId), n: it.n }));
      return `<button class="at-mini at-mini-empty" data-at="matt|${k}|${esc(it.parentId)}|${esc(it.slotId)}" title="${t}" aria-label="${t}"><span aria-hidden="true">+</span>${many ? `<small class="at-mini-n" aria-hidden="true">×${it.n}</small>` : ''}</button>`; };
    const noX = it => { if (WEAPON.has(k) && it.parentId === root._id && it.slotId === 'mod_magazine') return 'mag';
      const par = items.find(x => x._id === it.parentId), info = par && ui.slotInfo[par._tpl]; return info && (info.slots || []).some(sl => sl.name === it.slotId && sl.required) ? 'req' : ''; };
    const attPic = it => it.empty ? emptyPic(it) : withX(miniPic(one(it._tpl), slotLabel(it.slotId), `matt|${k}|${it.parentId}|${it.slotId}`), k, it, noX(it));
    // 빈 자리: 후보가 있고, 지금 세트 부품과 같이 못 다는 것만 있는 자리는 뺌(눌러도 고를 것이 없음)
    const openSlot = (it, sl) => (sl.candidates || []).length && !items.some(c => c.parentId === it._id && c.slotId === sl.name) && sl.candidates.some(c => !partClash(items, c));
    let rows = '';
    if (WEAPON.has(k)) {
      const by = new Map(), push = (kk, x) => { if (!by.has(kk)) by.set(kk, []); by.get(kk).push(x); };
      for (const it of items) if (it !== root && !it.location && !/^(cartridges|patron_in_weapon|camora)/i.test(it.slotId || '')) push(kindKey(it.slotId), it);
      // 빈 자리는 어느 부품이든(총 본체 포함) 탄 자리만 빼고 모두 + 로: 손잡이 완충 튜브의 개머리판(7차 후기 1), 핸드가드 캔티드·사이드 마운트 → 조준경,
      // 레일 → 레이저·플래시, 앞손잡이·양각대·총구 등(7차 추가 — 기본 빌드 162정 전수: 마운트 148·전술 134·조준경 91·앞손잡이 43·총구 41곳).
      // 같은 부품의 같은 종류·같은 후보 자리(핸드가드 레일 여러 곳)는 + 하나로 묶고 개수를 붙인다. 후보가 모두 같이 못 다는 것뿐인 자리는 뺌.
      const grp = new Map();
      for (const it of items) {
        if (it.location || /^(cartridges|patron_in_weapon|camora)/i.test(it.slotId || '')) continue;
        const info = ui.slotInfo[it._tpl]; if (!info) { loadSlots(it._tpl); continue; }
        for (const sl of info.slots || []) {
          const kk = kindKey(sl.name);
          if (/^(cartridges|patron_in_weapon|camora)/i.test(sl.name) || !openSlot(it, sl)) continue;
          const gk = it._id + '|' + kk + '|' + sl.candidates.join(',');
          if (grp.has(gk)) { grp.get(gk).n++; continue; }
          const e = { empty: true, parentId: it._id, slotId: sl.name, n: 1 }; grp.set(gk, e); push(kk, e);
        }
      }
      const rank = kk => { const i = KIND_ORDER.indexOf(kk); return i < 0 ? 99 : i; };
      rows = [...by.entries()].sort((a, b) => rank(a[0]) - rank(b[0])).map(([kk, l]) => miniRow(kindName(kk), l.map(attPic), 0, pre)).join('');
    } else {
      const plates = kids.filter(it => /plate/i.test(it.slotId || '')), inside = kids.filter(it => it.location);
      // 7차 후기: 헬멧 등 부속품(바이저·야간 장비 자리·마운트) — 단 것과 빈 자리 모두, 판·연질 방탄은 빼고. 단 부속품의 자리도 3단계까지.
      const acc = [], isAcc = n => !/plate|^specialslot/i.test(n || '') && !SOFT_RX.test(n || ''); // 주머니 특수 자리는 부속품 아님(헤드리스 확인 12-15)
      const walk = (it, d) => { if (d > 3) return; const info = ui.slotInfo[it._tpl]; if (!info) { loadSlots(it._tpl); return; }
        for (const sl of info.slots || []) { if (!isAcc(sl.name)) continue; const ch = items.find(c => c.parentId === it._id && c.slotId === sl.name);
          if (ch) { acc.push(ch); walk(ch, d + 1); } else if (openSlot(it, sl)) acc.push({ empty: true, parentId: it._id, slotId: sl.name }); } };
      walk(root, 0);
      rows = miniRow(T('방탄판', 'Plates'), plates.map(attPic), 0, pre) + miniRow(T('부속품', 'Accessories'), acc.map(attPic), 0, pre)
        + miniRow(T('안에 든 것', 'Inside'), inside.map(it => withX(miniPic(subTree(items, it), '', `minside|${k}|${it._id}`), k, it, '')), MINI_MAX, pre);
    }
    // 무기 카드에는 후보 줄: 지금 있는 다른 후보 사진 + 다른 세트에서 가져오기(2.0.8 — 오른쪽 칸을 내려야만 보이던 것)
    if (WEAPON.has(k)) rows += altRow(k, v);
    return rows ? (pre ? rows : `<div class="at-minis">${rows}</div>`) : '';
  }
  const altRow = (k, v) => `<div class="at-mg at-mg-alt"><small>${esc(tr(T('후보', 'Choices')))}</small><span class="at-mg-l">${(Array.isArray(v.alt) ? v.alt : []).filter(x => x && Array.isArray(x.items) && x.items[0]).map(x => miniPic(x.items, x.name || '', 'slot|' + k)).join('')}${btn('altfrom|' + k, esc(tr(T('다른 세트에서 가져오기', 'Take from another set'))), 'link')}</span></div>`;
  const WIDE = new Set(['FirstPrimaryWeapon', 'SecondPrimaryWeapon']);
  // 칸 카드(5차 후기): [칸 이름 | 고정] 상자 → 구분선 → 사진 상자(가운데·상자를 채움) → 이름 → 구분선 → 미리보기.
  // 카드는 div: 위쪽 큰 버튼이 칸 고르기, 미리보기 버튼은 따로(버튼 안 버튼 금지). 주무기 두 칸은 [사진 | 부착물] 두 단.
  function slotCell(s, k0, label, out) {
    const belt = k0 === 'Belt', k = belt ? 'ArmBand' : k0, v = slotVal(s, k), split = k === 'ArmBand' && beltOn(), other = split && modeOf(v) === 'fixed' && isBeltVal(v) !== belt, m = other ? 'gravity' : modeOf(v);
    // 7차 후기 3: 사진 상자를 누르면 그 칸 넓게 고르기(버튼 안 버튼이 아니라 동작 표시 — 클릭이 가장 가까운 data-at을 따름)
    const pickAt = ` data-at="slotpick|${k0}" title="${esc(tr(T('눌러서 넓게 고르기', 'Click to browse all')))}"`;
    let main = '', minis = '';
    if (m === 'fixed') {
      const root = v.items[0];
      main = `<span class="at-phbox"${pickAt}>${photo(v.items, 'slot') || `<span class="at-ph-n" aria-hidden="true">${esc(String(bname(root._tpl)).trim().slice(0, 2))}</span>`}</span><span class="at-pic">${esc(bname(root._tpl))}</span>${v.items.length > 1 && !WEAPON.has(k) ? `<span class="at-sub">${esc(fmt(tr(T('부품 {n}개', '{n} parts')), { n: v.items.length - 1 }))}</span>` : ''}${Array.isArray(v.alt) && v.alt.length ? `<span class="at-sub">${esc(fmt(tr(T('후보 {n}개', '{n} choices')), { n: v.alt.length + 1 }))}</span>` : ''}`;
      if (out) out.push(cardMinis(k, v, tr(label))); else minis = cardMinis(k, v);
    } else main = `<span class="at-phbox none"${pickAt}><span class="at-pic dim">${esc(tr(other ? (belt ? T('완장을 참', 'Armband worn') : T('벨트를 참', 'Belt worn')) : m === 'empty' ? T('비움', 'Empty') : T('Gravity가 조립', 'Gravity builds it')))}</span></span>`;
    return `<div class="at-slot ${m}${WIDE.has(k) && minis ? ' wide' : ''}${ui.slot === k && (!split || beltView(k) === belt) ? ' sel' : ''}${dropCls(k)}" data-atslot="${k}"${other ? '' : fxAttr('slot:' + k)}><button class="at-slot-b" data-at="slot|${k0}"><span class="at-top"><span class="at-lab">${esc(tr(label))}</span>${other ? '' : `<span class="at-mode">${esc(tr(MODE[m]))}</span>`}</span>${main}</button>${minis}</div>`;
  }
  // 장비 칸 묶음(2차 후기): 머리 4 / 완장·주머니 / 몸 3 / 무기(주무기 두 줄 + 권총·칼) / 옷. 묶음 사이 구분선.
  const SECS = [['head', [['Headwear', 'Earpiece', 'FaceCover', 'Eyewear']]], ['mid', [['ArmBand', 'Pockets']]], ['body', [['ArmorVest', 'TacticalVest', 'Backpack']]],
    ['wpn', [['FirstPrimaryWeapon'], ['SecondPrimaryWeapon'], ['Holster', 'Scabbard']]]];
  function slotSecs(s) {
    const lab = k => k === 'Belt' ? BELT : (SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1];
    // 7차 후기 6: 머리 줄(헬멧·헤드셋·마스크·안경)은 카드가 좁아 부속품이 카드 안에 쌓이면 줄 전체가 길어짐 → 줄 아래 한 줄 띠로(카드 높이는 그대로)
    const row = r => { const out = r.length >= 4 ? [] : null, cells = r.map(k => slotCell(s, k, lab(k), out)).join(''), strip = out && out.filter(Boolean).join('');
      return `<div class="at-srow c${r.length}">${cells}</div>${strip ? `<div class="at-rowminis">${strip}</div>` : ''}`; };
    return SECS.map(([cls, rows]) => `<div class="at-sec ${cls}">${rows.map(r => row(beltOn() ? r.flatMap(k => k === 'ArmBand' ? [k, 'Belt'] : [k]) : r)).join('')}</div>`).join('') + clothCells(s);
  }

  const HSEP = '<i class="at-hsep" aria-hidden="true"></i>';
  function board(s) {
    const gs = groupsOf();
    const head = `<div class="at-boardhead"><div class="at-namerow"><input class="at-name" value="${esc(sName(s))}" maxlength="64" data-at-in="name" aria-label="${esc(tr(T('세트 이름', 'Set name')))}"></div>
      <div class="at-headrow"><span class="at-hcap">${esc(tr(T('설정', 'Setup')))}</span>${btn('placebox', esc(tr(T('세트 배치', 'Place set'))), 'at-placebtn' + (ui.placeOpen ? ' on' : ''), ` aria-expanded="${!!ui.placeOpen}"`)}${HSEP}
      <select data-at-in="side" aria-label="${esc(tr(T('진영', 'Side')))}">${SIDES.map(([k, l]) => `<option value="${k}"${(s.side || 'any') === k ? ' selected' : ''}>${esc(tr(l))}</option>`).join('')}</select>${HSEP}
      <select data-at-in="group" aria-label="${esc(tr(T('그룹', 'Group')))}"><option value=""${s.group ? '' : ' selected'}>${esc(tr(T('그룹 없음', 'No group')))}</option>${gs.map(g => `<option value="${esc(g)}"${s.group === g ? ' selected' : ''}>${esc(g)}</option>`).join('')}<option value="\u0001new">${esc(tr(T('새 그룹…', 'New group…')))}</option></select></div>
      <div class="at-headrow at-headacts"><span class="at-hcap">${esc(tr(T('작업', 'Actions')))}</span>${badgeBtn(s.id)}${HSEP}${btn('panel|sample', esc(tr(T('레이드 뽑기', 'Raid roll'))))}${HSEP}${btn('dup', esc(tr(T('복제', 'Duplicate'))))}${HSEP}${btn('del', esc(tr(T('지우기', 'Delete'))), 'danger')}</div></div>${ui.placeOpen ? placeBox(s) : ''}`;
    const c = ui.checks[s.id];
    const probs = c && c.problems.length && !c.problems.includes('notready') ? `<div class="at-note warn at-fixnote at-probs"><ul>${c.problems.map(probRow).join('')}</ul><div class="at-probs-a">${btn('fixask', esc(tr(T('자동으로 고치기', 'Fix automatically'))), 'primary')}</div></div>` : '';
    const blx = Array.isArray(s.allowBlocked) && s.allowBlocked.length ? `<div class="at-note at-blnote">${esc(tr(T('블랙리스트 예외(이 세트만)', 'Blacklist exceptions (this set only)')))}: ${s.allowBlocked.map(t => `<span class="at-blx">${esc(bname(t))} ${btn('blx|' + t, esc(tr(T('예외 풀기', 'Remove exception'))), 'link')}</span>`).join('')}</div>` : '';
    const parts = c ? c.notes.filter(n => !n.startsWith('grid:')) : [], wrong = c ? c.notes.filter(n => n.startsWith('grid:')).map(n => n.split(':')) : [];
    const slotName = k => tr((SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1]);
    const notes = (parts.length ? `<div class="at-note">${esc(tr(T('봇에게 입힐 때 빠지는 부품', 'Parts left out when a bot wears it')))}: ${parts.map(n => esc(name(n.replace(/^dropped:/, '')))).join(', ')}</div>` : '')
      + (wrong.length ? `<div class="at-note">${esc(tr(T('그 칸이 받지 않는 물건이라 봇에게 입힐 때 빠집니다', 'Left out because that grid does not take them')))}: ${wrong.map(w => esc(`${bname(w[3])} (${slotName(w[1])})`)).join(', ')}</div>` : '');
    return `<section class="at-panel at-board">${head}<div class="at-slots">${slotSecs(s)}</div>${probs}${blx}${notes}${summary(s)}</section>`;
  }

  /* ---------- 세트 합계·빠진 것 경고 ---------- */
  // 짧은 정보가 없는 아이템은 한 번에 모아 서버 briefs로 묻는다(그린 뒤 마이크로태스크로 한 번)
  ui.briefTried = new Set(); let briefQ = null;
  function wantBriefs(ids) {
    for (const id of ids) if (id && !ui.briefs[id] && !ui.briefTried.has(id)) { ui.briefTried.add(id); (briefQ = briefQ || new Set()).add(id); }
    if (!briefQ || briefQ.going) return;
    const q = briefQ; q.going = true;
    Promise.resolve().then(async () => {
      briefQ = null; const all = [...q];
      // 서버 한도(600)에 맞춰 나눠 묻는다 — 넘친 것은 '물어봤음'으로만 남아 이름 대신 코드가 보였음(12-14)
      for (let i = 0; i < all.length; i += 600) {
        let r = null;
        try { r = await apiQuiet('briefs', { ids: all.slice(i, i + 600) }); } catch (_) { }
        if (r && r.items && typeof r.items === 'object') Object.assign(ui.briefs, r.items);
      }
      if (isOpen()) H.rerender();
    });
  }
  const signed = (n, unit = '') => (n >= 0 ? '+' : '−') + Math.abs(Math.round(n)) + unit;
  function summary(s) {
    const fixed = SLOTS.map(([k]) => [k, slotVal(s, k)]).filter(([, v]) => modeOf(v) === 'fixed' && Array.isArray(v.items) && v.items.length);
    if (!fixed.length) return '';
    const all = fixed.flatMap(([, v]) => v.items);
    wantBriefs(all.map(it => it._tpl));
    let kg = 0, price = 0, ergo = 0, recoil = 0;
    for (const it of all) {
      const b = ui.briefs[it._tpl]; if (!b) continue;
      const n = it.upd && +it.upd.StackObjectsCount > 1 ? +it.upd.StackObjectsCount : 1;
      kg += (+b.kg || 0) * n; price += (+b.price || 0) * n; ergo += +b.ergo || 0; recoil += +b.recoil || 0;
    }
    const warn = [], noMag = [], noPlate = [], needs = new Set();
    for (const [k, v] of fixed) {
      const root = v.items[0];
      if (WEAPON.has(k) && !v.items.some(it => /^mod_magazine/i.test(it.slotId || ''))) noMag.push(bname(root._tpl));
      for (const it of v.items) {
        const info = ui.slotInfo[it._tpl]; if (!info) { if (it === root) loadSlots(it._tpl); continue; }
        const kids = v.items.filter(c => c.parentId === it._id);
        const plates = info.slots.filter(sl => /plate/i.test(sl.name));
        if (it === root && plates.length && !plates.some(sl => kids.some(c => c.slotId === sl.name))) noPlate.push(bname(root._tpl));
        if (info.slots.some(sl => sl.required && (sl.candidates || []).length && !kids.some(c => c.slotId === sl.name))) needs.add(bname(root._tpl));
      }
    }
    // 7차 후기: 같이 못 다는 부품 짝(게임 ConflictingItems) — Gravity가 봇에게 입힐 때 뒤의 것을 뺌
    // 빠지는 쪽 = Gravity 규칙(LoadoutPick.Clean): 뒤의 것, 단 뒤의 것이 필수 자리(AS VAL 손잡이 등)이고 앞의 것은 아니면 앞의 것
    const pairs = [], gone = [];
    for (const [, v] of fixed) { const l = v.items.filter(it => !it.location);
      const req = it => { const p = v.items.find(x => x._id === it.parentId), inf = p && ui.slotInfo[p._tpl], sl = inf && inf.slots.find(x => x.name === it.slotId); return !!(sl && sl.required); };
      for (let i = 0; i < l.length; i++) for (let j = i + 1; j < l.length; j++) if (cxHas(l[i]._tpl, l[j]._tpl) || cxHas(l[j]._tpl, l[i]._tpl)) {
        pairs.push(bname(l[i]._tpl) + ' + ' + bname(l[j]._tpl)); gone.push(bname((req(l[j]) && i > 0 && !req(l[i]) ? l[i] : l[j])._tpl)); } }
    if (pairs.length) warn.push(fmt(tr(T('같이 못 다는 부품: {n} — 봇에게 입힐 때 빠지는 것: {d}', 'Parts that cannot be fitted together: {n} — left out on bots: {d}')), { n: pairs.join(', '), d: [...new Set(gone)].join(', ') }));
    if (noMag.length) warn.push(fmt(tr(T('탄창 없는 총: {n} — 봇이 쏘지 못합니다', 'Gun without a magazine: {n} — bots cannot fire it')), { n: noMag.join(', ') }));
    if (noPlate.length) warn.push(fmt(tr(T('방탄판이 빈 방탄복: {n}', 'Armor with empty plate slots: {n}')), { n: noPlate.join(', ') }));
    if (needs.size) warn.push(fmt(tr(T('필수 자리가 빈 것: {n} — 상세에서 "필수 자리 채우기"', 'Empty required slots: {n} — use "Fill required slots"')), { n: [...needs].join(', ') }));
    // 배치한 티어보다 2단계 넘게 높은 장비(카탈로그 자동/수동 티어)
    const tiers = [];
    for (const r of Object.values((state.appletree || {}).place || {})) for (const [t, p] of Object.entries(r || {})) if (p && Array.isArray(p.sets) && p.sets.some(e => e && e.id === s.id) && /^\d$/.test(t)) tiers.push(+t + 1);
    if (tiers.length && ui.cat) {
      const top = Math.max(...tiers), cat = new Map(ui.cat.map(x => [x.id, x])), over = fixed.map(([k, v]) => [k, cat.get(v.items[0]._tpl)]).filter(([, x]) => x && tierOf(x) > top + 1);
      // 12-14 후기: 쉼표 한 줄이 아니라 장비마다 한 줄(칸 · 티어 · 이름), 줄 사이 구분선
      if (over.length) warn.push({ html: `<li class="at-overli"><span class="at-pk">${esc(tr(T('티어 초과', 'Tier too high')))}</span><span class="at-pv"><b>${esc(fmt(tr(T('T{t}까지 배치했는데 더 높은 티어 장비', 'Placed up to T{t} but uses higher-tier gear')), { t: top }))}</b><ul class="at-over">${over.map(([k, x]) => `<li class="at-overrow"><span class="at-overslot">${esc(slotTitle(k, slotVal(s, k)))}</span><span class="at-tier at-num">T${tierOf(x)}</span><span class="at-overname">${esc(tr(T(x.ko || x.en, x.en || x.ko)))}</span></li>`).join('')}</ul></span></li>` });
    }
    // 섬광 차단(안경·바이저 등): 칸마다 최고값
    const blinds = fixed.map(([k, v]) => { let bl = 0; for (const it of v.items) { const b = ui.briefs[it._tpl]; if (b) bl = Math.max(bl, +b.blind || 0); } return bl ? [k, v, bl] : null; }).filter(Boolean);
    // 등에 멘 총(주무기 2) 무게 — 근력 엘리트(51)면 빼고 계산
    let kgBack = 0; { const v = slotVal(s, 'SecondPrimaryWeapon'); if (modeOf(v) === 'fixed') for (const it of v.items) { const b = ui.briefs[it._tpl]; if (b) kgBack += (+b.kg || 0) * (it.upd && +it.upd.StackObjectsCount > 1 ? +it.upd.StackObjectsCount : 1); } }
    const loads = botLoads(s, kg, kgBack), open = sumOpen();
    const kv = (label, val) => `<div class="at-kv"><span>${esc(tr(label))}</span><b class="at-num">${val}</b></div>`;
    const box = `<div class="at-sumbox"><button class="at-sum-h" data-at="sumfold" aria-expanded="${open}"><i class="at-chev" aria-hidden="true"></i>${esc(tr(T('장비 요약', 'Gear summary')))}<span class="at-muted at-num">${kg.toFixed(1)} kg · ₽${won(price)}</span></button>
      ${open ? `<div class="at-sum-b"${fxAttr('sum')}><div class="at-kvs">${kv(T('무게', 'Weight'), kg.toFixed(2) + ' kg')}${kv(T('가치', 'Value'), '₽' + won(price))}${kv(T('인체공학', 'Ergonomics'), signed(ergo))}${kv(T('반동', 'Recoil'), signed(recoil, '%'))}${blinds.map(([k, v, bl]) => `<div class="at-kv at-kv2"><span>${esc(tr(T('섬광 차단', 'Flash block')))}</span><b class="at-num">${Math.round(bl * 100)}%</b><span class="at-kvn">${esc(bname(v.items[0]._tpl))}</span></div>`).join('')}</div>
      ${owBar(s.id, kg, loads)}${loadTable(loads, usesOf(s.id).length)}</div>` : ''}</div>`;
    return `<div class="at-sumgrid">${box}${armorBox(fixed)}${tierBox(fixed)}${weaponBox(fixed)}</div>${warn.length ? `<div class="at-note warn at-fixnote at-probs"><ul>${warn.map(w => typeof w === "string" ? textRow(w) : w.html).join('')}</ul>${needs.size ? `<div class="at-probs-a">${btn('fixask', esc(tr(T('자동으로 고치기', 'Fix automatically'))), 'primary')}</div>` : ''}</div>` : ''}`;
  }
  // 방탄 표(4차 후기 5번): 판·연질 방탄 부품마다 부위·등급·재질·내구, 몸·머리 평균 등급. 안에 방탄 부품이 든 겉감은 부품으로만 셈.
  const MAT = { UHMWPE: T('초고분자 폴리에틸렌', 'UHMWPE'), Aramid: T('아라미드', 'Aramid'), Combined: T('복합재', 'Combined'), Titan: T('티타늄', 'Titanium'),
    Aluminium: T('알루미늄', 'Aluminium'), ArmoredSteel: T('방탄강', 'Armored steel'), Ceramic: T('세라믹', 'Ceramic'), Glass: T('방탄 유리', 'Glass') };
  const matLabel = m => m ? tr(MAT[m] || T(String(m), String(m))) : '';
  const slotTitle = (k, v) => tr(slotName(k, v));
  const HEAD_SLOTS = new Set(['Headwear', 'FaceCover', 'Earpiece', 'Eyewear']);
  function armorRows(fixed) {
    const rows = [];
    for (const [k, v] of fixed) {
      if (WEAPON.has(k)) continue;
      for (const it of v.items) {
        const b = ui.briefs[it._tpl]; if (!b || !(+b.ac > 0)) continue;
        if (v.items.some(c => c.parentId === it._id && +((ui.briefs[c._tpl] || {}).ac) > 0)) continue;
        rows.push({ k, it, b, head: HEAD_SLOTS.has(k), where: it.parentId ? slotLabel(it.slotId) : slotTitle(k, v) });
      }
    }
    return rows;
  }
  const avgOf = l => l.length ? Math.round(l.reduce((a, r) => a + (+r.b.ac || 0), 0) / l.length * 10) / 10 : 0;
  function armorBox(fixed) {
    const rows = armorRows(fixed); if (!rows.length) return '';
    const body = rows.filter(r => !r.head), head = rows.filter(r => r.head);
    const sumLine = [body.length ? fmt(tr(T('몸 평균 {a} · 최고 {m}', 'Body avg {a} · max {m}')), { a: avgOf(body), m: Math.max(...body.map(r => +r.b.ac)) }) : '',
      head.length ? fmt(tr(T('머리 평균 {a} · 최고 {m}', 'Head avg {a} · max {m}')), { a: avgOf(head), m: Math.max(...head.map(r => +r.b.ac)) }) : ''].filter(Boolean).join(' · ');
    const tr_ = r => `<tr><th scope="row" title="${esc((r.b.zones || []).join(', '))}">${esc(r.where)}</th><td><span class="at-cl2">${esc(bname(r.it._tpl))}</span></td><td class="at-num"><b class="at-acl c${Math.min(6, +r.b.ac)}">${+r.b.ac}</b></td><td class="at-mat">${esc(matLabel(r.b.mat))}</td><td class="at-num">${+r.b.dur ? Math.round(+r.b.dur) : '—'}</td></tr>`;
    const softRow = l => { const sl = l.filter(r => isSoft(r.it)); if (!sl.length) return '';
      return `<tr class="at-tsoft"><th scope="row" colspan="2"><button class="at-tsoft-b" data-at="armsoft" aria-expanded="${!!ui.softTab}"><i class="at-chev" aria-hidden="true"></i>${esc(tr(T('기본 연질 방탄', 'Built-in soft armor')))} <span class="at-muted">${esc(softSum(sl.map(r => r.it)))}</span></button></th><td class="at-num"><b class="at-acl c${Math.min(6, Math.max(...sl.map(r => +r.b.ac)))}">${Math.max(...sl.map(r => +r.b.ac))}</b></td><td colspan="2"></td></tr>${ui.softTab ? sl.map(tr_).join('') : ''}`; };
    const group = (l, cap) => l.length ? `<tbody><tr class="at-tgrp"><th colspan="5">${esc(tr(cap))}</th></tr>${l.filter(r => !isSoft(r.it)).map(tr_).join('')}${softRow(l)}</tbody>` : '';
    if (!sOpen('armor')) return `<div class="at-sumbox at-abox">${sHead('armor', tr(T('방탄', 'Armor')), sumLine)}</div>`;
    return `<div class="at-sumbox at-abox">${sHead('armor', tr(T('방탄', 'Armor')), sumLine)}<div class="at-sum-b at-tscroll"${fxAttr('sb:armor')}><table class="at-atab">
      <thead><tr><th>${esc(tr(T('부위', 'Part')))}</th><th>${esc(tr(T('아이템', 'Item')))}</th><th class="at-num">${esc(tr(T('등급', 'Class')))}</th><th>${esc(tr(T('재질', 'Material')))}</th><th class="at-num">${esc(tr(T('내구', 'Durability')))}</th></tr></thead>
      ${group(head, T('머리', 'Head'))}${group(body, T('몸', 'Body'))}</table></div></div>`;
  }
  // 장비 티어 표(4차 후기 8번): 칸마다 카탈로그 티어(수동 > 자동), 평균·최고
  function tierBox(fixed) {
    if (!ui.cat) return '';
    const cat = new Map(ui.cat.map(x => [x.id, x]));
    const rows = fixed.map(([k, v]) => { const x = cat.get(v.items[0]._tpl); return { k, v, t: x ? tierOf(x) : 0 }; });
    const known = rows.filter(r => r.t > 0); if (!known.length) return '';
    const avg = Math.round(known.reduce((a, r) => a + r.t, 0) / known.length * 10) / 10, top = Math.max(...known.map(r => r.t));
    const right = fmt(tr(T('평균 T{a} · 최고 T{m}', 'Avg T{a} · max T{m}')), { a: avg, m: top });
    if (!sOpen('tier')) return `<div class="at-sumbox at-tbox">${sHead('tier', tr(T('장비 티어', 'Gear tiers')), right)}</div>`;
    return `<div class="at-sumbox at-tbox">${sHead('tier', tr(T('장비 티어', 'Gear tiers')), right)}<div class="at-sum-b"${fxAttr('sb:tier')}><table class="at-atab at-ttab"><tbody>
      ${rows.map(r => `<tr><th scope="row">${esc(slotTitle(r.k, r.v))}</th><td><span class="at-cl2">${esc(bname(r.v.items[0]._tpl))}</span></td><td class="at-num">${r.t ? `<b class="at-tierb t${r.t}">T${r.t}</b>` : '<span class="at-muted">—</span>'}</td></tr>`).join('')}</tbody></table></div></div>`;
  }
  // 이 세트를 입는 봇(4차 후기 — 근력·체력 연동): 배치된 봇마다 Gravity 봇 능력치(티어 규칙 반영). 근력 1레벨 = 과적 기준 +0.6%(최대 +30%),
  // 근력 엘리트(51)는 등에 멘 총 무게를 빼고 계산. Gravity가 능력치를 못 주면 null → 게임 기본 기준만.
  const strPct = lv => Math.min(0.3, 0.006 * Math.max(0, +lv || 0));
  function botLoads(s, kg, kgBack) {
    if (typeof H.botStat !== 'function') return null;
    const by = new Map();
    for (const u of usesOf(s.id)) {
      let st = null; try { st = H.botStat(u.r, u.t === 'any' ? 0 : +u.t + 1); } catch (_) { }
      if (!st || !Array.isArray(st.hp) || !Array.isArray(st.str)) continue;
      const o = by.get(u.r) || { r: u.r, tiers: [], hp: [Infinity, -Infinity], str: [Infinity, -Infinity] };
      o.tiers.push(u.t); o.hp = [Math.min(o.hp[0], st.hp[0]), Math.max(o.hp[1], st.hp[1])]; o.str = [Math.min(o.str[0], st.str[0]), Math.max(o.str[1], st.str[1])];
      by.set(u.r, o);
    }
    if (!by.size) return null;
    const L = ui.limits || { start: 26, max: 77 };
    return [...by.values()].map(o => { const eff = o.str[0] >= 51 ? kg - kgBack : kg, start = Math.round(L.start * (1 + strPct(o.str[0])) * 10) / 10, startHi = Math.round(L.start * (1 + strPct(o.str[1])) * 10) / 10;
      return Object.assign(o, { eff, start, startHi, over: eff >= start }); });
  }
  const rng = (a, b, d = 0) => { const f = x => d ? (Math.round(x * 10) / 10).toString() : String(Math.round(x)); return a === b ? f(a) : f(a) + '~' + f(b); };
  function loadTable(loads, placed) {
    if (!loads && placed) return `<p class="at-hint">${esc(tr(T('배치한 봇의 근력·체력을 Gravity에서 받지 못해 게임 기본 기준(과적 시작 26 kg)으로 봅니다.', 'Could not get strength and health for the placed bots from Gravity, so the game default limit (overweight from 26 kg) is used.')))}</p>`;
    if (!loads) return `<p class="at-hint">${esc(tr(T('봇에 배치하면 그 봇의 근력·체력(Gravity 봇 능력치)에 맞춰 과적 기준을 보여 줍니다.', 'Place the set on bots to see the overweight limit for their strength and health (Gravity bot stats).')))}</p>`;
    const tl = o => o.tiers.includes('any') ? tierLabel('any') : o.tiers.map(tierLabel).join(' ');
    const rows = loads.slice(0, 12).map(o => `<tr class="${o.over ? 'over' : ''}"><th scope="row">${esc(roleLabel(o.r))} <span class="at-muted">${esc(tl(o))}</span></th><td class="at-num">${rng(o.hp[0], o.hp[1])}</td><td class="at-num">${rng(o.str[0], o.str[1], 1)}</td><td class="at-num">${rng(o.start, o.startHi, 1)} kg</td><td>${esc(o.over ? tr(T('과적', 'Over')) : tr(T('표준', 'OK')))}</td></tr>`).join('');
    const lh = `<button class="at-subh" data-at="sbox|load" aria-expanded="${sOpen('load')}"><i class="at-chev" aria-hidden="true"></i>${esc(fmt(tr(T('입는 봇별 과적 기준 ({n})', 'Overweight limit per bot ({n})')), { n: loads.length }))}</button>`;
    if (!sOpen('load')) return lh;
    return lh + `<div class="at-tscroll"${fxAttr('sb:load')}><table class="at-atab at-ltab"><thead><tr><th>${esc(tr(T('입는 봇', 'Bots')))}</th><th class="at-num">${esc(tr(T('체력', 'Health')))}</th><th class="at-num">${esc(tr(T('근력', 'Strength')))}</th><th class="at-num">${esc(tr(T('과적 시작', 'Overweight at')))}</th><th>${esc(tr(T('상태', 'State')))}</th></tr></thead><tbody>${rows}</tbody></table></div>
      ${loads.length > 12 ? `<p class="at-hint">${esc(fmt(tr(T('외 {n}개 봇', '+{n} more bots')), { n: loads.length - 12 }))}</p>` : ''}<p class="at-hint">${esc(tr(T('근력 1레벨마다 과적 기준 +0.6%(최대 +30%). 근력 51(엘리트)은 등에 멘 총 무게를 빼고 셉니다.', 'Each Strength level adds 0.6% to the limit (up to +30%). Strength 51 (elite) does not count the gun on the back.')))}</p>`;
  }
  const sumOpen = () => { if (ui.sumOpen == null) ui.sumOpen = lsGet('appletree.sum', true) !== false; return ui.sumOpen; };
  // 긴 표 접기(사용자 12-14 "목록이 긴 것들은 닫을 수 있게"): 요약 안 표(방탄·장비 티어·무기·봇별 과적)와 배치 표 봇 묶음. 기본 펼침, 접은 것은 기억.
  const sfolds = () => { if (!ui.sfold) ui.sfold = lsGet('appletree.sfold', {}) || {}; return ui.sfold; };
  const sOpen = k => !sfolds()[k];
  const sHead = (k, title, right) => `<button class="at-sum-h" data-at="sbox|${k}" aria-expanded="${sOpen(k)}"><i class="at-chev" aria-hidden="true"></i>${esc(title)}<span class="at-muted at-num">${esc(right || '')}</span></button>`;
  // 과적 막대: 게임 전역 표의 과적 시작·최대(서버 limits). 기준보다 무거우면 노란 글씨. 무게가 바뀌면 전 값에서 새 값으로 늘어남.
  function loadLimits() {
    if (ui.limits || ui.busy === 'limits') return; ui.busy = 'limits';
    Promise.resolve(apiQuiet('limits')).then(r => { ui.limits = r && !r.error ? { start: +r.start || 26, max: +r.max || 77 } : { start: 26, max: 77 }; }).catch(() => { ui.limits = { start: 26, max: 77 }; })
      .then(() => { if (ui.busy === 'limits') ui.busy = ''; if (isOpen()) H.rerender(); });
  }
  function owBar(id, kg, loads) {
    if (!ui.limits) loadLimits();
    const B = ui.limits || { start: 26, max: 77 }, weak = loads && loads.length ? loads.slice().sort((a, b) => a.start - b.start)[0] : null;
    const L = weak ? { start: weak.start, max: Math.round(B.max * (1 + strPct(weak.str[0])) * 10) / 10 } : B;
    if (weak) kg = weak.eff;
    const max = Math.max(L.max, L.start + 1, kg), over = kg >= L.start, f = Math.min(1, kg / max);
    // 무게가 바뀌면 전 값에서 늘어나는 움직임 — 바뀐 뒤 0.6초 안의 다시 그리기(사진·검사 응답)에도 같은 시작값을 유지
    ui.owLast = ui.owLast || {}; const now = Date.now(), last = ui.owLast[id];
    if (!last || Math.abs(last.f - f) > 0.001) ui.owLast[id] = { f, from: last ? last.f : null, t: now };
    const o = ui.owLast[id], grow = o.from != null && now - o.t < 600 ? ` grow" style="--from:${o.from.toFixed(3)}` : '';
    return `<div class="at-ow${over ? ' over' : ''}"><div class="at-ow-l"><span>${esc(over ? tr(T('과적', 'Overweight')) : tr(T('표준 무게', 'Normal weight')))}</span><span class="at-num">${kg.toFixed(1)} / ${L.start} kg${weak ? ` <span class="at-muted">(${esc(fmt(tr(T('가장 약한 봇: {r}', 'weakest bot: {r}')), { r: roleLabel(weak.r) }))})</span>` : ''}</span></div>
      <div class="at-ow-t" role="meter" aria-label="${esc(tr(T('무게', 'Weight')))}" aria-valuemin="0" aria-valuemax="${max.toFixed(0)}" aria-valuenow="${kg.toFixed(1)}"><i class="at-ow-f${grow}" style="transform:scaleX(${f.toFixed(3)})"></i><s style="left:${(L.start * 100 / max).toFixed(1)}%" title="${esc(fmt(tr(T('과적 시작 {n} kg', 'Overweight from {n} kg')), { n: L.start }))}"></s></div></div>`;
  }
  // 무기 상자: 고정 무기마다 인체공학(총 + 부품)·반동(부품 % 반영)·명중 보정·발사 속도
  function weaponBox(fixed) {
    const rows = fixed.filter(([k]) => WEAPON.has(k)).map(([k, v]) => {
      const root = v.items[0], rb = ui.briefs[root._tpl]; if (!rb) return '';
      let ergo = +rb.ergo || 0, rec = 0, acc = 0;
      for (const it of v.items.slice(1)) { const b = ui.briefs[it._tpl]; if (!b) continue; ergo += +b.ergo || 0; rec += +b.recoil || 0; acc += +b.acc || 0; }
      const up = (+rb.rup || 0) * (1 + rec / 100), back = (+rb.rback || 0) * (1 + rec / 100);
      const label = (SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1];
      const kv = (l, val) => `<div class="at-kv"><span>${esc(tr(l))}</span><b class="at-num">${val}</b></div>`;
      return `<div class="at-wrow"><div class="at-wname"><span class="at-muted">${esc(tr(label))}</span><b>${esc(bname(root._tpl))}</b></div><div class="at-kvs">${kv(T('인체공학', 'Ergonomics'), Math.round(ergo))}${up ? kv(T('수직 반동', 'Vertical recoil'), Math.round(up)) : ''}${back ? kv(T('수평 반동', 'Horizontal recoil'), Math.round(back)) : ''}${kv(T('명중 보정', 'Accuracy'), signed(acc, '%'))}${+rb.rof ? kv(T('발사 속도', 'Fire rate'), (+rb.rof) + ' rpm') : ''}</div></div>`;
    }).join('');
    if (!rows) return '';
    const head = sHead('weap', tr(T('무기', 'Weapons')), tr(T('부품 반영 · 대략값', 'With parts · approximate')));
    return `<div class="at-sumbox at-wbox">${head}${sOpen('weap') ? `<div class="at-sum-b"${fxAttr('sb:weap')}>${rows}</div>` : ''}</div>`;
  }
  // 문제 한 줄을 [종류 | 무엇 + 다음 줄 안내]로 나눔(5차 후기 — 한 줄 긴 글이 읽기 어려움)
  const probRow = p => textRow(probText(p));
  function textRow(t) {
    const i = t.indexOf(': '), head = i > 0 && i < 30 ? t.slice(0, i) : '', rest = head ? t.slice(i + 2) : t, j = rest.indexOf(' — ');
    const what = j >= 0 ? rest.slice(0, j) : rest, hint = j >= 0 ? rest.slice(j + 3) : '';
    return `<li><span class="at-pk">${esc(head || tr(T('문제', 'Problem')))}</span><span class="at-pv"><b>${esc(what)}</b>${hint ? `<small>${esc(hint)}</small>` : ''}</span></li>`;
  }
  function probText(p) {
    const [k, v, w] = String(p).split(':');
    const n = v ? name(v) : '';
    if (k === 'clash') return fmt(tr(T('같이 못 입는 장비: {a} ↔ {b} — 하나를 바꾸거나 위에서 "같이 못 입는 장비 허용"을 켜세요. 이대로는 이 세트를 쓰지 않습니다', 'Gear that cannot be worn together: {a} ↔ {b} — change one, or turn on "Allow gear that clashes" above. Until then this set is skipped')), { a: bname(v), b: bname(w || '') });
    return k === 'missing' ? fmt(tr(T('없는 아이템: {n}(모드를 뺐나요?) — 이 세트는 쓰지 않습니다', 'Missing item: {n} (mod removed?) — this set is skipped')), { n })
      : k === 'blocked' ? fmt(tr(T('막힌 아이템: {n}(블랙리스트·꺼진 모드) — 이 봇·티어에서는 쓰지 않습니다', 'Blocked item: {n} (blacklist or disabled mod) — skipped for this bot and tier')), { n })
        : k === 'slot' ? fmt(tr(T('칸에 맞지 않음: {n}', 'Does not fit its slot: {n}')), { n })
          : k === 'format' ? tr(T('세트 형식이 맞지 않습니다', 'The set is malformed')) : p;
  }

  // 옷: AppleTree 옷 목록(상의·하의 전부)에서 세트 진영에 맞는 것만. 목록을 못 받으면 예전처럼 Gravity 모드 옷 목록.
  function clothListFor(s, part) {
    loadClothing();
    const side = s && (s.side === 'usec' || s.side === 'bear') ? s.side : '';
    return (ui.clothList || (ui.clothing || []).map(x => ({ id: x.id, part: String(x.part || '').toLowerCase(), sides: x.sides || [], ko: name(x.id), en: name(x.id) })))
      .filter(x => x.part === part && (!side || (x.sides || []).includes(side)));
  }
  // 옷 티어(5차 후기): Gravity 옷 레벨(상인 판매 레벨) → Gravity 레벨 티어 표. 모르면 0(티어 거르기에서 빠짐)
  function clothTier(x) {
    const lv = +(x && x.lv) || 0; if (!lv) return 0;
    let ts = null; try { ts = H.state().gear.tiers; } catch (_) { }
    if (!Array.isArray(ts) || !ts.length) return 0;
    for (let i = 0; i < ts.length; i++) if (lv >= +ts[i].min && lv <= +ts[i].max) return i + 1;
    return lv < +ts[0].min ? 1 : ts.length;
  }
  const clothLabel = x => (H.lang() === 'en' ? x.en || x.ko : x.ko || x.en) || x.id;
  // 옷: 큰 칸 두 개(상의·하의), 누르면 옷 넓게 고르기
  function clothCells(s) {
    const cl = s.clothes || {};
    const cell = (part, label) => {
      const v = cl[part], x = v ? clothListFor(null, part).find(c => c.id === v) : null;
      return `<div class="at-slot cloth ${v ? 'fixed' : 'gravity'}"><button class="at-slot-b" data-at="cloth|${part}"><span class="at-top"><span class="at-lab">${esc(tr(label))}</span><span class="at-mode">${esc(v ? tr(MODE.fixed) : tr(MODE.gravity))}</span></span><span class="at-phbox${v ? '' : ' none'}">${v ? photoHtml(clothState(v), 'slot') : `<span class="at-pic dim">${esc(tr(T('Gravity 옷', 'Gravity clothing')))}</span>`}</span>${v ? `<span class="at-pic">${esc(x ? clothLabel(x) : name(v))}</span>` : ''}</button></div>`;
    };
    return `<div class="at-sec cloth"><div class="at-srow c2">${cell('body', T('상의', 'Top'))}${cell('feet', T('하의', 'Pants'))}</div></div>`;
  }
  // 12-14 후기: 옷 진영 묶음 — USEC만 / BEAR만 / 둘 다 / 그 밖(스캐브·보스 옷 등)
  const CLOTH_SIDES = [['usec', T('USEC 전용', 'USEC only')], ['bear', T('BEAR 전용', 'BEAR only')], ['both', T('공통', 'Both')], ['other', T('이외 (보스 옷 등)', 'Other (boss outfits etc.)')]];
  const sideKind = x => { const l = (x && x.sides) || [], u = l.includes('usec'), b = l.includes('bear'); return u && b ? 'both' : u ? 'usec' : b ? 'bear' : 'other'; };
  function pickCloth(part) {
    const s = cur(); if (!s) return;
    openPicker({ title: tr(part === 'body' ? T('상의 고르기', 'Pick a top') : T('하의 고르기', 'Pick pants')), noMeta: true, cur: (s.clothes || {})[part] || '',
      list: () => [{ id: '', ko: 'Gravity 옷 (봇별 장비대로)', en: 'Gravity clothing (per-bot gear)' }].concat(clothListFor(s, part).map(x => ({ id: x.id, ko: x.ko || x.en || x.id, en: x.en || x.ko || x.id, tier: clothTier(x), sideKind: sideKind(x) }))), tiers: true, sides: true,
      photoOf: id => id ? photoHtml(clothState(id), 'card') : '',
      onPick: id => { const e = curEdit(); if (!e) return; e.clothes = e.clothes || {}; if (id) e.clothes[part] = id; else delete e.clothes[part]; done(e.id); } });
  }

  function inspector(s) {
    const k = ui.slot, bv = beltView(k), label = bv ? BELT : (SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1], v = slotVal(s, k), split = k === 'ArmBand' && beltOn();
    const other = split && modeOf(v) === 'fixed' && isBeltVal(v) !== bv, m = other ? '' : modeOf(v);
    const modes = ['fixed', 'empty', 'gravity'].filter(x => !(k === 'Pockets' && x === 'empty')).map(x => `<button data-at="mode|${x}" aria-pressed="${m === x}">${esc(tr(MODE[x]))}</button>`).join('');
    let body = '';
    if (m === 'fixed') {
      const parts = v.items.slice(1).map(it => `<li><span>${esc(it.slotId || '')}</span><b>${esc(name(it._tpl))}</b></li>`).join('');
      const ps = photoState(v.items);
      const pic = ps && ps.state === 'ready' ? photo(v.items, 'big') + btn('photo|redo|' + ps.hash, esc(tr(T('사진 다시 그리기', 'Redraw picture'))), 'link')
        : ps && ps.state === 'failed' ? `<p class="at-note">${esc(tr(T('사진 없음 — 이름 표시', 'No picture — showing the name')))}</p>${btn('photo|redo|' + ps.hash, esc(tr(T('이 사진 다시 그리기', 'Redraw this picture'))), 'link')}` : photo(v.items, 'big');
      const tree = attTree(v.items), info = ui.slotInfo[v.items[0]._tpl], pb = plateBoxes(v.items);
      const tr2 = tree || (parts && !(info && !info.loading) ? `<ul class="at-parts">${parts}</ul>` : ''), gb = gridBoard(v.items);
      body += `<div class="at-isec"><div class="at-item">${pic}<b>${esc(name(v.items[0]._tpl))}</b><span class="at-muted">${esc(v.items[0]._tpl)}</span></div>${photoNote(k)}${WEAPON.has(k) ? partsBar(v) : ''}<div class="at-altbox${dropCls(k)}" data-atslot="${k}">${altBar(v, k)}</div></div>${pb ? `<div class="at-isec">${pb}</div>` : ''}${tr2 ? `<div class="at-isec">${tr2}</div>` : ''}${gb ? `<div class="at-isec">${gb}</div>` : ''}`;
    }
    if (split) body += `<p class="at-hint at-isec">${esc(tr(other ? (bv ? T('지금은 완장을 고른 세트입니다. 벨트를 고르면 완장 대신 찹니다.', 'This set wears an armband. Pick a belt to wear it instead.') : T('지금은 벨트를 고른 세트입니다. 완장을 고르면 벨트 대신 찹니다.', 'This set wears a belt. Pick an armband to wear it instead.'))
      : T('벨트와 완장은 게임에서 같은 자리라 하나만 찹니다. "비움"과 "Gravity"는 둘 다에 적용됩니다.', 'Belts and armbands share one slot in the game, so a bot wears only one. "Empty" and "Gravity" apply to both.')))}</p>`;
    // 가방 물건(2.0.6): 세트마다 — 세트에 담은 대로 / 비우고 / Gravity 봇 가방 설정대로
    if (k === 'Backpack' && m !== 'empty') { const bag = s.bag === 'empty' || s.bag === 'gravity' ? s.bag : 'set';
      const opt = m === 'fixed' ? [['set', T('세트에 담은 대로', 'As in the set')], ['empty', T('비우고 나옴', 'Empty')], ['gravity', T('Gravity 설정대로', 'Gravity setting')]] : [['set', T('Gravity 설정대로', 'Gravity setting')], ['empty', T('비우고 나옴', 'Empty')]];
      const now = m !== 'fixed' && bag === 'gravity' ? 'set' : bag;
      body += `<div class="at-isec"><div class="at-sub-h">${esc(tr(T('가방 물건', 'Backpack items')))}</div><div class="at-seg at-bagm" role="group">${opt.map(([x, l]) => `<button data-at="bagm|${x}" aria-pressed="${now === x}">${esc(tr(l))}</button>`).join('')}</div><p class="at-hint">${esc(tr(now === 'empty' ? T('이 세트를 입은 봇은 가방을 늘 비우고 나옵니다.', 'Bots in this set always carry an empty backpack.') : now === 'gravity' || m !== 'fixed' ? T('장비 메뉴의 "봇 가방" 설정을 따릅니다. 아래 칸에 담은 물건은 쓰지 않습니다.', 'Follows the "Bot backpacks" setting in the Loadout menu. Items placed in the cells below are not used.') : T('아래 칸에 담은 물건이 그대로 들어갑니다. 담은 것이 없으면 장비 메뉴의 "봇 가방" 설정을 따릅니다.', 'Items placed in the cells below go in as they are. With nothing placed, the "Bot backpacks" setting in the Loadout menu applies.')))}</p></div>`; }
    const pocket = k === 'Pockets';
    // 직접 담지 않은 물건은 어디서 오는지(2.0.8): 봇별 장비 표의 음식·음료·주머니/리그 전리품 줄
    if ((pocket || k === 'TacticalVest') && m !== 'empty') { const own = m === 'fixed' && v.items.some(x => x.location && x.parentId === v.items[0]._id);
      body += `<p class="at-hint at-isec">${esc(tr(own ? T('이 칸에 담은 물건만 들어갑니다. 탄창을 담지 않았으면 봇의 예비 탄창은 빈자리에 남습니다.', 'Only the items you placed here go in. If you placed no magazines, the bot keeps its own spares in the free space.')
        : T('직접 담지 않은 물건은 봇별 아이템 표의 개수대로 들어갑니다.', 'Items you did not place follow the counts in the per-bot item table.')))}${own ? '' : ' ' + btn('loottable', esc(tr(T('표 열기', 'Open the table'))), 'link')}</p>`; }
    // 12-14 후기: 단추 + 설명을 한 묶음으로, 묶음 사이 구분선
    const act = (b, d) => `<div class="at-isec at-act"><div class="at-act-b">${b}</div><p class="at-hint">${esc(d)}</p></div>`;
    if (m === 'gravity' && altSources(k).length) body += act(btn('altfrom|' + k, esc(tr(T('다른 세트에서 가져오기', 'Take from another set')))), tr(T('다른 세트의 이 칸을 복사해 넣기', 'Copy this slot from another set')));
    if (m !== 'empty' && !pocket) body += act(btn('pickopen', esc(tr(T('넓게 고르기', 'Browse all'))), 'primary'), tr(T('출처·티어·가격·등급으로 거르기', 'Filter by source, tier, price, class')));
    if (pocket) body += (m !== 'empty' ? pocketPicker(v) : '') + `<p class="at-hint">${esc(tr(T('주머니 종류를 고르면 봇이 그 주머니를 씁니다. "Gravity"로 두면 게임이 봇마다 정한 주머니입니다. 주머니에 넣을 탄창·약·수류탄은 칸을 누르거나 아래 "탄·약·수류탄"에서 고릅니다.', 'Pick a pocket type and bots use it. Left on "Gravity", each bot keeps the pockets the game gives it. Put magazines, meds and grenades in by clicking a cell or under "Ammo, meds, grenades".')))}</p>`;
    else if (WEAPON.has(k)) body += act(btn('panel|import', esc(tr(T('게임 빌드 가져오기', 'Import a game build')))), tr(T('무기는 부품·탄창까지 맞춘 게임 빌드를 가져와 씁니다(탄창 없는 총은 봇이 못 씀).', 'Weapons come from game builds with parts and a magazine (a gun without a magazine is skipped).')));
    else if (m !== 'empty') body += picker(k);
    body += `<p class="at-hint at-isec">${esc(tr(T('"Gravity"로 두면 이 칸은 봇별 장비 표와 확률대로 조립합니다.', 'Left on "Gravity", this slot follows the per-bot gear tables and chances.')))} ${btn('', esc(tr(T('봇별 장비 열기', 'Open per-bot gear'))), 'link', ' data-nav="roles"')}</p>`;
    return `<section class="at-panel at-insp"><header>${esc(tr(label))}</header><div class="at-seg at-modes" role="group">${modes}</div>${body}<div class="at-isec at-contents">${contents(s)}</div></section>`;
  }

  // 방탄판 사진 칸(4차 후기 5·6번): 판 자리마다 사진 상자 — 누르면 그 자리 판 고르기(바로 갈아끼기). 판 넣는 조끼도 같은 모양.
  function plateBoxes(items) {
    const root = items[0], info = root && ui.slotInfo[root._tpl]; if (!info) return '';
    const pl = info.slots.filter(sl => /plate/i.test(sl.name)); if (!pl.length) return '';
    wantBriefs(items.filter(c => c.parentId === root._id).map(c => c._tpl));
    const box = sl => {
      const ch = items.find(c => c.parentId === root._id && c.slotId === sl.name), b = ch && ui.briefs[ch._tpl];
      return `<button class="at-plate${ch ? '' : ' empty'}" data-at="att|${esc(root._id)}|${esc(sl.name)}"${fxAttr('plate:' + sl.name)} title="${esc(tr(T('눌러서 이 자리 판 바꾸기', 'Click to change the plate here')))}"><span class="at-plate-l">${esc(slotLabel(sl.name))}</span>`
        + `${ch ? photo(one(ch._tpl), 'plate') || '<span class="at-ph plate" aria-hidden="true"></span>' : '<span class="at-ph plate none" aria-hidden="true"></span>'}<b>${esc(ch ? bname(ch._tpl) : tr(T('비어 있음', 'Empty')))}</b>`
        + `${b && +b.ac ? `<em>${esc(fmt(tr(T('{c}등급 · {m}', 'Class {c} · {m}')), { c: +b.ac, m: matLabel(b.mat) || '—' }))}</em>` : ''}</button>`;
    };
    return `<div class="at-sub-h">${esc(tr(T('방탄판 (눌러서 바로 갈아끼기)', 'Plates (click to swap)')))}</div><div class="at-plates">${pl.map(box).join('')}</div>`;
  }
  // 사진 안내(4차 후기 0번): 사진은 게임이 메인 메뉴에 있을 때 그려짐 — 무기는 부착물을 바꿀 때마다 새로 그림
  function photoNote(k) {
    if (!ui.photo.on) return '';
    const off = !ui.photo.client;
    return `<p class="at-hint at-phnote${off ? ' off' : ''}">${esc(tr(off ? T('지금 게임이 꺼져 있어 새 사진을 그리지 못합니다. 게임을 켜서 메인 메뉴에 두면 그려집니다.', 'The game is off, so new pictures cannot be drawn. Start the game and leave it at the main menu.')
      : WEAPON.has(k) ? T('부착물을 바꾸면 게임(메인 메뉴)이 총 사진을 새로 그립니다.', 'When you change parts, the game (main menu) redraws the gun picture.') : T('사진은 게임(메인 메뉴)이 그립니다.', 'Pictures are drawn by the game at the main menu.')))}</p>`;
  }
  // 주머니 고르기(4차 후기 9번): 게임 주머니 틀 전부 — 종류마다 칸 모양(조끼 칸처럼)·특수 자리 수
  ui.pockets = null;
  function loadPockets() {
    if (ui.pockets || ui.busy === 'pockets') return; ui.busy = 'pockets';
    Promise.resolve(apiQuiet('pockets')).then(r => { ui.pockets = r && !r.error && Array.isArray(r.pockets) ? r.pockets : []; if (r && r.items && typeof r.items === 'object') Object.assign(ui.briefs, r.items); })
      .catch(() => { ui.pockets = []; }).then(() => { if (ui.busy === 'pockets') ui.busy = ''; if (isOpen()) H.rerender(); });
  }
  function pocketPicker(v) {
    if (!ui.pockets) { loadPockets(); return `<p class="at-muted">${esc(tr(T('주머니 목록을 불러오는 중…', 'Loading pockets…')))}</p>`; }
    if (!ui.pockets.length) return `<p class="at-note">${esc(tr(T('주머니 목록을 받지 못했습니다', 'Could not load the pocket list')))}</p>`;
    const curId = modeOf(v) === 'fixed' ? v.items[0]._tpl : '';
    const card = p => { const gs = (p.grids || []).filter(g => +g.h > 0 && +g.v > 0), cells = gs.reduce((a, g) => a + g.h * g.v, 0);
      const mini = `<span class="at-pkmini" aria-hidden="true">${gs.map(g => `<i style="--w:${+g.h};--h:${+g.v}"></i>`).join('')}</span>`;
      return `<li>${btn('pick|' + p.id, `${mini}<span class="at-row-n"><b>${esc(bname(p.id))}</b><small class="at-muted">${esc(fmt(tr(T('칸 {g}개 · 모두 {c}칸', '{g} grid(s) · {c} cells')), { g: gs.length, c: cells }) + (+p.special ? ' · ' + fmt(tr(T('특수 자리 {n}', '{n} special slot(s)')), { n: +p.special }) : ''))}</small></span>`, 'at-row at-pkrow' + (p.id === curId ? ' sel' : ''), p.id === curId ? ' aria-current="true"' : '')}</li>`; };
    return `<div class="at-picker at-pockets"><ul>${ui.pockets.map(card).join('')}</ul></div>`;
  }
  function picker(k) {
    if (!ui.cat) { loadCatalog(); return `<p class="at-muted">${esc(tr(T('아이템 목록을 불러오는 중…', 'Loading items…')))}</p>`; }
    const q = ui.q.trim().toLowerCase();
    const list = ui.cat.filter(x => inSlot(x, k)).filter(x => !q || (x.ko || '').toLowerCase().includes(q) || (x.en || '').toLowerCase().includes(q) || x.id === q);
    const bad = clashMap(cur(), k);
    const rows = list.slice(0, 60).map(x => { const why = bad && bad[x.id], inner = `${cardPhoto(x.id, 'sm') || '<span class="at-ph sm" aria-hidden="true"></span>'}<span class="at-row-n"><b>${esc(tr(T(x.ko || x.en || x.id, x.en || x.ko || x.id)))}</b>${why ? `<small>${esc(clashText(why))}</small>` : x.mod ? `<small class="at-muted">${esc(x.source || 'mod')}</small>` : ''}</span><em>T${tierOf(x) || 1}</em>`;
      return `<li>${why ? `<button class="at-btn at-row off" disabled>${inner}</button>` : btn('pick|' + x.id, inner, 'at-row')}</li>`; }).join('');
    return `<div class="at-picker"><input type="search" value="${esc(ui.q)}" placeholder="${esc(tr(T('이름으로 찾기', 'Search by name')))}" data-at-in="q">
      <ul>${rows || `<li class="at-muted">${esc(tr(T('맞는 아이템이 없습니다', 'No matching items')))}</li>`}</ul>${list.length > 60 ? `<p class="at-muted">${esc(fmt(tr(T('{n}개 중 60개 — 이름으로 좁히세요', '60 of {n} — narrow by name')), { n: list.length }))}</p>` : ''}</div>`;
  }

  /* ---------- 넓은 고르기 창(팝업) ---------- */
  // 칸·부착물·탄창·조끼 안 물건이 모두 이 창을 쓴다: openPicker({title, filter, onPick}).
  // 거르기: 출처(전체·바닐라·모드별) · 티어(수동 티어 우선) · 가격 범위 · 방탄 등급 이상 · 이름. 60개씩 그리고 더 보기.
  const PKF0 = () => ({ q: '', src: 'all', kind: '', side: '', tier: 0, cls: 0, pmin: '', pmax: '', sort: 'tier', page: 1, compat: false });
  // 아이템 종류: 서버 briefs의 kind(게임 분류), 없으면 카탈로그 cat으로 대신
  const KINDS = [['weapon', T('무기', 'Weapons')], ['melee', T('근접 무기', 'Melee')], ['grenade', T('수류탄', 'Grenades')], ['ammo', T('탄', 'Ammo')], ['ammobox', T('탄 상자', 'Ammo boxes')],
    ['magazine', T('탄창', 'Magazines')], ['med', T('의약품', 'Meds')], ['stim', T('주사기', 'Stims')], ['food', T('음식·음료', 'Food & drink')], ['key', T('열쇠·카드', 'Keys')],
    ['money', T('돈', 'Money')], ['info', T('정보', 'Info')], ['plate', T('방탄판', 'Plates')], ['mod', T('부품', 'Mods')], ['container', T('보관함', 'Containers')], ['gear', T('장비', 'Gear')],
    ['barter', T('물물교환', 'Barter')], ['other', T('기타', 'Other')]];
  const CAT_KIND = { weapon: 'weapon', med: 'med', ammo: 'ammo', key: 'key', loot: 'barter', scope: 'mod', gear: 'gear', armor: 'gear', helmet: 'gear', backpack: 'gear' };
  const kindOf = x => (x && (x.kind || (ui.briefs[x.id] || {}).kind || CAT_KIND[x.cat])) || 'other';
  ui.pk = null; ui.pkf = PKF0();
  const store = (k, v) => { try { if (v === undefined) return JSON.parse(localStorage.getItem(k) || '[]'); localStorage.setItem(k, JSON.stringify(v)); } catch (_) { } return []; };
  // 티어를 모르는 것(부착물 등 카탈로그 밖)은 0 — 카드에 티어 표시를 안 한다
  const tierOf = x => (x ? (x.manualTier != null ? +x.manualTier : +x.autoTier) : 0) || 0;
  const won = n => { try { return Math.round(+n || 0).toLocaleString('en-US'); } catch (_) { return String(Math.round(+n || 0)); } };
  const WEAPON_SLOTS_FOR_COMPAT = ['FirstPrimaryWeapon', 'SecondPrimaryWeapon', 'Holster'];
  function openPicker(o) {
    ui.pk = o; ui.pkf = PKF0(); H.rerender();
    if (o.compatFor && o.compatFor.length) Promise.resolve(apiQuiet('compat', { w: o.compatFor })).then(r => { if (ui.pk !== o) return; o.compat = new Set([].concat(r && r.mags || [], r && r.ammo || [])); H.rerender(); }).catch(() => { });
  }
  // Gravity 블랙리스트(봇·티어 상관없이 한 번이라도 올라간 것)
  const blIds = () => { let l = null; try { l = (H.state() || {}).blacklist; } catch (_) { } return new Set(Array.isArray(l) ? l.map(e => e && (typeof e === 'string' ? e : e.id)).filter(Boolean) : []); };
  function closePicker() { if (!ui.pk) return; ui.pk = null; H.rerender(); }
  function pkList(bad) {
    const f = ui.pkf, q = f.q.trim().toLowerCase(), off = x => (bad && bad[x.id] ? 1 : 0);
    const base = (typeof ui.pk.list === 'function' ? ui.pk.list() : ui.pk.list) || (ui.cat || []).filter(x => x && x.id && ui.pk.filter(x));
    // 세트·옷 고르기(noMeta): 거르기·정렬 없이 준 순서 그대로, 이름 찾기만
    if (ui.pk.noMeta) return { base, list: base.filter(x => (!f.tier || +x.tier === f.tier) && (!f.side || x.sideKind === f.side) && (!q || (x.ko || '').toLowerCase().includes(q) || (x.en || '').toLowerCase().includes(q) || (x.sub || '').toLowerCase().includes(q))), fav: new Set() };
    let l = base.filter(x => (f.src === 'all' || (f.src === 'vanilla' ? !x.mod : x.mod && 'mod:' + (x.source || 'mod') === f.src)) && (!f.kind || kindOf(x) === f.kind)
      && (!f.tier || tierOf(x) === f.tier) && (!f.cls || (+x.armorClass || 0) >= f.cls)
      && (f.pmin === '' || (+x.price || 0) >= +f.pmin) && (f.pmax === '' || (+x.price || 0) <= +f.pmax)
      && (!f.compat || !ui.pk.compat || ui.pk.compat.has(x.id))
      && (!q || (x.ko || '').toLowerCase().includes(q) || (x.en || '').toLowerCase().includes(q) || x.id === q));
    const fav = new Set(store('appletree.fav')), by = { price: x => -(+x.price || 0), tier: x => -tierOf(x), cls: x => -(+x.armorClass || 0) }[f.sort];
    const nm = x => String(H.lang() === 'en' ? x.en || x.ko : x.ko || x.en);
    l = l.slice().sort((a, b) => (off(a) - off(b)) || (fav.has(b.id) - fav.has(a.id)) || (by ? by(a) - by(b) : 0) || nm(a).localeCompare(nm(b)));
    return { base, list: l, fav };
  }
  const STAR = '<svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><path d="M8 1.6l1.9 4 4.3.5-3.2 3 .9 4.3L8 11.2 4.1 13.4l.9-4.3-3.2-3 4.3-.5z" fill="currentColor"/></svg>';
  function pop() {
    if (!ui.pk) return '';
    if (!ui.cat && !ui.pk.noMeta) { loadCatalog(); return ''; }
    const bad = ui.pk.clashSlot ? clashMap(cur(), ui.pk.clashSlot) : (typeof ui.pk.bad === 'function' ? ui.pk.bad() : ui.pk.bad) || null;
    const f = ui.pkf, { base, list, fav } = pkList(bad);
    const mods = [...new Set(base.filter(x => x.mod).map(x => x.source || 'mod'))].sort();
    const seg = (key, opts) => `<div class="at-seg">${opts.map(([v, l]) => `<button data-at="pkf|${key}|${esc(v)}" aria-pressed="${String(f[key]) === String(v)}">${esc(l)}</button>`).join('')}</div>`;
    const armor = base.some(x => +x.armorClass > 0);
    const kinds = KINDS.filter(([k]) => base.some(x => kindOf(x) === k));
    const kindSeg = kinds.length > 1 ? `<div class="at-sub-h">${esc(tr(T('종류', 'Kind')))}</div><div class="at-seg at-kseg">${[['', T('전체', 'All')]].concat(kinds).map(([v, l]) => `<button data-at="pkf|kind|${esc(v)}" aria-pressed="${f.kind === v}">${esc(tr(l))}${v ? ` <span class="at-num">${base.filter(x => kindOf(x) === v).length}</span>` : ''}</button>`).join('')}</div>` : '';
    const compatSeg = ui.pk.compatFor && ui.pk.compatFor.length ? `<div class="at-sub-h">${esc(tr(T('세트 무기', 'Set weapons')))}</div><div class="at-seg"><button data-at="pkf|compat|1" aria-pressed="${!!f.compat}">${esc(tr(T('맞는 탄창·탄약만', 'Matching mags & ammo only')))}${ui.pk.compat ? ` <span class="at-num">${base.filter(x => ui.pk.compat.has(x.id)).length}</span>` : ''}</button></div>` : '';
    const side = `<aside class="at-pop-f">${compatSeg}
      <div class="at-sub-h">${esc(tr(T('출처', 'Source')))}</div>${seg('src', [['all', tr(T('전체', 'All'))], ['vanilla', tr(T('바닐라', 'Vanilla'))]].concat(mods.map(m => ['mod:' + m, m])))}
      <div class="at-sub-h">${esc(tr(T('티어', 'Tier')))}</div><div class="at-seg">${[1, 2, 3, 4, 5, 6, 7].map(t => `<button data-at="pkf|tier|${t}" aria-pressed="${f.tier === t}">T${t}</button>`).join('')}</div>
      <div class="at-sub-h">${esc(tr(T('가격(₽)', 'Price (₽)')))}</div><div class="at-pop-price"><input type="number" min="0" step="1000" inputmode="numeric" value="${esc(f.pmin)}" placeholder="${esc(tr(T('최소', 'Min')))}" data-at-in="pkf|pmin" aria-label="${esc(tr(T('최소 가격', 'Minimum price')))}"><span>–</span><input type="number" min="0" step="1000" inputmode="numeric" value="${esc(f.pmax)}" placeholder="${esc(tr(T('최대', 'Max')))}" data-at-in="pkf|pmax" aria-label="${esc(tr(T('최대 가격', 'Maximum price')))}"></div>
      ${armor ? `<div class="at-sub-h">${esc(tr(T('방탄 등급 이상', 'Armor class at least')))}</div>${seg('cls', [['0', tr(T('전체', 'All'))]].concat([2, 3, 4, 5, 6].map(c => [String(c), String(c)])))}` : ''}
      <div class="at-sub-h">${esc(tr(T('정렬', 'Sort')))}</div>${seg('sort', [['tier', tr(T('티어', 'Tier'))], ['price', tr(T('가격', 'Price'))], ['name', tr(T('이름', 'Name'))]].concat(armor ? [['cls', tr(T('등급', 'Class'))]] : []))}
      ${kindSeg}
      <button class="at-btn link" data-at="pkf|reset|1">${esc(tr(T('거르기 지우기', 'Clear filters')))}</button></aside>`;
    const shown = list.slice(0, 60 * f.page);
    if (ui.pk.grouped) {
      const shownIds = new Set(list.map(x => x.id)), byId = new Map(list.map(x => [x.id, x]));
      ui.pkFold = ui.pkFold || {};
      const scard = x => { const on = ui.pk.isSel(x.id), d = tierDist(x.id);
        return `<li><button class="at-card at-scard2${on ? ' sel' : ''}" aria-pressed="${on}" data-at="pkpick|${esc(x.id)}"><b>${esc(tr(T(x.ko, x.en)))}</b>
          <span class="at-card-s">${esc(d.u.length ? whereLine(d.u) : tr(T('아직 안 씀', 'Not used yet')))}</span>${d.top ? `<span class="at-card-m"><em>${esc(topText(d))}</em></span>` : ''}</button></li>`; };
      const blocks = groupsOf().concat([NOGRP]).map(g => {
        const ids = setsIn(g).map(s => s.id).filter(id => shownIds.has(id)); if (!ids.length) return '';
        const open = !ui.pkFold[g || '-'], gid = 'g:' + g, gsel = !!g && ui.pk.isSel(gid);
        return `<section class="at-pkg"><div class="at-pkg-h"><button class="at-grp-h" data-at="pkgf|${esc(g || '-')}" aria-expanded="${open}"><i class="at-chev" aria-hidden="true"></i>${esc(g || tr(T('그룹 없음', 'No group')))}<span class="at-muted">${ids.length}</span></button>
          ${g ? `<button class="at-btn${gsel ? ' primary' : ''}" data-at="pkpick|${esc(gid)}" aria-pressed="${gsel}">${esc(gsel ? tr(T('그룹 전부 빼기', 'Remove whole group')) : tr(T('그룹 전부 넣기', 'Add whole group')))}</button>` : ''}</div>
          ${open ? `<ul class="at-cards">${ids.map(id => scard(byId.get(id))).join('')}</ul>` : ''}</section>`;
      }).join('');
      return `<div class="at-pop" role="dialog" aria-modal="true" aria-label="${esc(ui.pk.title)}"><div class="at-pop-back" data-at="pkclose"></div>
      <div class="at-pop-box"><header><b>${esc(ui.pk.title)}</b><input type="search" value="${esc(f.q)}" placeholder="${esc(tr(T('이름으로 찾기', 'Search by name')))}" data-at-in="pkf|q" aria-label="${esc(tr(T('이름으로 찾기', 'Search by name')))}">
        <span class="at-muted at-num">${esc(fmt(tr(T('{n}개', '{n} items')), { n: list.length }))}</span><span class="at-sp"></span>${btn('pkclose', esc(tr(T('닫기', 'Close'))))}</header>
      <div class="at-pop-body one"><div class="at-pop-main">${blocks || `<p class="at-empty">${esc(tr(T('맞는 세트가 없습니다', 'No matching sets')))}</p>`}</div></div></div></div>`;
    }
    const BL = ui.pk.noMeta ? new Set() : blIds(), allowBl = new Set((cur() || {}).allowBlocked || []);
    const cards = shown.map(x => { const why = bad && bad[x.id], bl = BL.has(x.id); return `<li><button class="at-card${(ui.pk.isSel ? ui.pk.isSel(x.id) : ui.pk.cur === x.id) ? ' sel' : ''}${why ? ' off' : ''}"${ui.pk.multi ? ` aria-pressed="${!!ui.pk.isSel(x.id)}"` : ''}${why ? ` disabled title="${esc(clashText(why))}"` : ` data-at="pkpick|${esc(x.id)}"`}>${ui.pk.photoOf ? ui.pk.photoOf(x.id) : cardPhoto(x.id, 'card')}<b title="${esc(tr(T(x.ko || x.en || x.id, x.en || x.ko || x.id)))}">${esc(tr(T(x.ko || x.en || x.id, x.en || x.ko || x.id)))}</b>
        ${ui.pk.noMeta ? (x.sub ? `<span class="at-card-s">${esc(x.sub)}</span>` : '') : `<span class="at-card-m">${tierOf(x) ? `<em class="t${tierOf(x)}">T${tierOf(x)}</em>` : ''}${+x.armorClass > 0 ? `<em>${esc(tr(T('등급', 'Class')))} ${+x.armorClass}</em>` : ''}<span class="at-num">₽${won(x.price)}</span></span>`}
        ${why ? `<span class="at-card-x">${esc(clashText(why))}</span>` : ui.pk.noMeta ? (x.tier ? `<span class="at-card-m"><em class="t${+x.tier}">T${+x.tier}</em></span>` : '') : `<span class="at-card-s">${esc(x.mod ? x.source || 'mod' : tr(T('바닐라', 'Vanilla')))}</span>`}${bl ? `<span class="at-card-bl">${esc(tr(allowBl.has(x.id) ? T('블랙리스트 · 이 세트 예외', 'Blacklisted · allowed here') : T('블랙리스트', 'Blacklisted')))}</span>` : ''}</button>
        ${ui.pk.noMeta ? '' : `<button class="at-fav" data-at="pkfav|${esc(x.id)}" aria-pressed="${fav.has(x.id)}" aria-label="${esc(tr(T('즐겨찾기', 'Favorite')))}">${STAR}</button>`}</li>`; }).join('');
    const q0 = f.q.trim().toLowerCase(), inBase = ui.pk.only && q0 ? new Set(base.map(x => x.id)) : null;
    const refused = inBase ? (ui.cat || []).filter(x => x && x.id && !inBase.has(x.id) && ((x.ko || '').toLowerCase().includes(q0) || (x.en || '').toLowerCase().includes(q0))).slice(0, 12)
      .map(x => { const w = ui.pk.refuse(x.id) || ui.pk.only; return `<li><button class="at-card off" disabled title="${esc(w)}">${cardPhoto(x.id, 'card')}<b>${esc(tr(T(x.ko || x.en || x.id, x.en || x.ko || x.id)))}</b><span class="at-card-x">${esc(w === ui.pk.only ? tr(T('이 칸에 못 넣음', 'Not allowed here')) : w)}</span></button></li>`; }).join('') : '';
    return `<div class="at-pop" role="dialog" aria-modal="true" aria-label="${esc(ui.pk.title)}"><div class="at-pop-back" data-at="pkclose"></div>
      <div class="at-pop-box"><header><b>${esc(ui.pk.title)}</b><input type="search" value="${esc(f.q)}" placeholder="${esc(tr(T('이름으로 찾기', 'Search by name')))}" data-at-in="pkf|q" aria-label="${esc(tr(T('이름으로 찾기', 'Search by name')))}">
        <span class="at-muted at-num">${esc(fmt(tr(T('{n}개', '{n} items')), { n: list.length }))}</span><span class="at-sp"></span>${btn('pkclose', esc(tr(T('닫기', 'Close'))))}</header>
      ${ui.pk.only ? `<p class="at-pop-only">${esc(ui.pk.only)}</p>` : ''}${ui.pk.note ? `<p class="at-pop-only at-pop-note" role="status">${esc(ui.pk.note())}</p>` : ''}
      ${ui.pk.noMeta && ui.pk.tiers ? `<div class="at-pop-tbar"><span class="at-muted">${esc(tr(T('티어', 'Tier')))}</span><div class="at-seg">${[1, 2, 3, 4, 5, 6, 7].map(t => `<button data-at="pkf|tier|${t}" aria-pressed="${f.tier === t}">T${t}</button>`).join('')}</div><span class="at-muted">${esc(tr(T('Gravity 옷 레벨 티어 기준', 'By Gravity outfit level tiers')))}</span></div>` : ''}
      ${ui.pk.noMeta && ui.pk.sides ? `<div class="at-pop-tbar"><span class="at-muted">${esc(tr(T('진영', 'Side')))}</span><div class="at-seg">${CLOTH_SIDES.map(([k2, l]) => `<button data-at="pkf|side|${k2}" aria-pressed="${f.side === k2}">${esc(tr(l))}</button>`).join('')}</div></div>` : ''}
      <div class="at-pop-body${ui.pk.noMeta ? ' one' : ''}">${ui.pk.noMeta ? '' : side}<div class="at-pop-main">${cards || refused ? `<ul class="at-cards">${cards}${refused}</ul>` : `<p class="at-empty">${esc(tr(T('맞는 아이템이 없습니다 — 거르기를 줄여 보세요', 'No matching items — loosen the filters')))}</p>`}
        ${list.length > shown.length ? `<div class="at-more">${btn('pkmore', esc(fmt(tr(T('더 보기 ({n}개 남음)', 'Show more ({n} left)')), { n: list.length - shown.length })))}</div>` : ''}</div></div></div></div>`;
  }
  // 팝업 키보드: / = 찾기 칸, 화살표 = 카드 사이 이동(찾기 칸에서 ↓ = 첫 카드), Enter = 고르기(버튼 기본 동작)
  function pkKeys(e, tag) {
    if (typeof document === 'undefined' || !document.querySelector) return;
    const search = document.querySelector('.at-pop-box header input[type=search]');
    if (e.key === '/' && tag !== 'INPUT' && search) { if (e.preventDefault) e.preventDefault(); search.focus(); return; }
    const focused = document.activeElement;
    if ((e.key === 'Enter' || e.key === ' ') && focused && focused.classList && focused.classList.contains('at-card')) { if (e.preventDefault) e.preventDefault(); focused.click(); return; }
    if (!/^Arrow(Up|Down|Left|Right)$/.test(e.key)) return;
    const cards = [...document.querySelectorAll('.at-pop .at-card')]; if (!cards.length) return;
    const i = cards.indexOf(document.activeElement);
    if (i < 0) { if (tag === 'INPUT' && e.key !== 'ArrowDown') return; if (e.preventDefault) e.preventDefault(); cards[0].focus(); return; }
    const top = cards[0].getBoundingClientRect().top, cols = Math.max(1, cards.filter(c => Math.abs(c.getBoundingClientRect().top - top) < 4).length);
    const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -cols, ArrowDown: cols }[e.key], j = i + step;
    if (e.preventDefault) e.preventDefault();
    if (j < 0 && e.key === 'ArrowUp' && search) return search.focus();
    const c = cards[Math.max(0, Math.min(cards.length - 1, j))]; c.focus(); if (c.scrollIntoView) c.scrollIntoView({ block: 'nearest' });
  }
  function pkAct(a, x, y) {
    if (a === 'pkclose') return closePicker();
    if (a === 'pkmore') { ui.pkf.page++; return H.rerender(); }
    if (a === 'pkgf') { ui.pkFold = ui.pkFold || {}; ui.pkFold[x] = !ui.pkFold[x]; return H.rerender(); }
    if (a === 'pkfav') { const l = store('appletree.fav'), i = l.indexOf(x); if (i >= 0) l.splice(i, 1); else l.unshift(x); store('appletree.fav', l.slice(0, 200)); return H.rerender(); }
    if (a === 'pkpick') { const p = ui.pk;
      if (p && !p.noMeta && !p.grouped && blIds().has(x) && !((cur() || {}).allowBlocked || []).includes(x) && !(p.multi && p.isSel && p.isSel(x))) {
        const pl = (typeof p.list === 'function' ? p.list() : p.list) || ui.cat || [], pe = pl.find(z => z && z.id === x);
        if (!askOk('pkpick|' + x, fmt(tr(T('블랙리스트에 올라간 아이템입니다: {n}\n예 — 이 세트에서만 예외로 씁니다(다른 봇 장비에서는 그대로 막힘)\n아니오 — 넣지 않습니다',
          'This item is on the blacklist: {n}\nYes — allow it in this set only (other bot gear stays blocked)\nNo — do not add it')), { n: pe ? tr(T(pe.ko || pe.en || x, pe.en || pe.ko || x)) : bname(x) }), { yes: T('예', 'Yes'), no: T('아니오', 'No') })) return;
        const e = curEdit(); if (e) e.allowBlocked = [...new Set((e.allowBlocked || []).concat(x))];
      }
      if (p && p.multi) { p.onPick(x); return H.rerender(); } ui.pk = null; if (p && typeof p.onPick === 'function') p.onPick(x); else H.rerender(); return; }
    if (a === 'pkf') {
      const f = ui.pkf;
      if (x === 'reset') ui.pkf = Object.assign(PKF0(), { q: f.q });
      else if (x === 'tier' || x === 'cls') f[x] = f[x] === +y ? 0 : +y;
      else if (x === 'src' || x === 'sort' || x === 'kind') f[x] = y || '';
      else if (x === 'side') f.side = f.side === y ? '' : (y || '');
      else if (x === 'compat') f.compat = !f.compat;
      ui.pkf.page = 1; return H.rerender();
    }
  }
  // 칸 고르기: 그 장비 칸에 맞는 아이템만. 지금 세트와 같이 못 입는 것은 흐리게(고르지 못함).
  function pickSlot(k) {
    const label = beltView(k) ? BELT : (SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1], v = slotVal(cur(), k);
    openPicker({ title: tr(label), cur: modeOf(v) === 'fixed' ? v.items[0]._tpl : '', clashSlot: k, filter: x => inSlot(x, k),
      onPick: id => setSlot(k, id) });
  }
  // 칸을 고정: 게임 기본 프리셋이 있으면 완성형(총 = 부품·탄창, 방탄복 = 연질 방탄·판)을 새 id로, 없으면 뿌리만 + 필수 자리 채우기.
  // 후보(alt)·가중치(w)는 남기고 지금 편집 중인 트리만 바꾼다.
  async function setSlot(k, id) {
    if (!(id in ui.presets)) await fetchPresets([id]);
    for (let n = 0; n < 60 && ui.presets[id] === undefined; n++) await new Promise(r => setTimeout(r, 50)); // 다른 요청이 묻는 중
    const s = curEdit(); if (!s) return; s.slots = s.slots || {};
    const t = treeOf(id), items = t ? reId(t) : [{ _id: newId(), _tpl: id }], old = s.slots[k];
    // 8차: 조끼·가방을 바꾸면 안에 넣어 둔 물건(자동 탄창 줄 것 빼고)을 새 칸으로 옮긴다 — 전에는 다 사라졌음
    snapshot(old); // 고른 것이 바뀌면 그 후보의 이름·탄 지정은 뜻을 잃으므로 뺀다
    const oldItems = old && Array.isArray(old.items) ? old.items : [], oldRoot = oldItems[0];
    const inside = oldRoot ? oldItems.filter(x => x.parentId === oldRoot._id && x.location && !x.mr) : [];
    s.slots[k] = old && typeof old === 'object' ? Object.assign({}, old, { items }) : { items };
    for (const f of ALT_KEYS) delete s.slots[k][f];
    fx('slot:' + k, 'in');
    done(s.id);
    if (inside.length) await carryInside(s.id, k, items[0]._id, oldItems, inside);
    // 탄창 줄(예비 탄창)이 이 칸에 들어 있었으면 새 칸 기준으로 다시 넣음
    if (MR_HOLDERS.includes(k)) for (const wk of Object.keys((s.contents && s.contents.magRows) || {})) await relayoutMags(s.id, wk);
    fillRequired(s.id, k, items[0]._id);
  }
  // 8차: 바꾼 조끼·가방에 안에 든 물건을 옮겨 담음 — 같은 격자 이름·자리가 비면 그 자리, 아니면 넣을 수 있는 격자의 첫 빈자리(탄창 속 탄 등 아래 것 통째로). 못 넣은 수는 알림.
  async function carryInside(setId, k, rootId, oldItems, inside) {
    const find = () => { const se = edit().sets.find(x => x && x.id === setId), v = slotVal(se, k); return v && Array.isArray(v.items) && v.items[0] && v.items[0]._id === rootId ? v : null; };
    let v = find(); if (!v) return; const tpl = v.items[0]._tpl;
    wantBriefs(inside.map(x => x._tpl));
    loadGrids(tpl); await wait(() => ui.gridInfo[tpl] && !ui.gridInfo[tpl].loading);
    const allow = {}; for (const t of new Set(inside.map(x => x._tpl))) allow[t] = await gridsForItem(tpl, t);
    await wait(() => inside.every(x => ui.briefs[x._tpl]), 20);
    v = find(); const gi = ui.gridInfo[tpl]; if (!v || !gi || !Array.isArray(gi.grids)) return;
    const root = v.items[0]; let miss = 0, kind = 0;
    for (const it of inside) {
      const ok = allow[it._tpl] || []; if (!ok.length) { kind++; continue; } let at = null, g0 = null;
      const same = gi.grids.find(g => g.name === it.slotId && ok.includes(g.name));
      if (same) { const r = rotOf(it.location), [w, h] = dimsOf(it._tpl, r), x = +it.location.x || 0, y = +it.location.y || 0; if (fits(v.items, root, same, x, y, w, h, null)) { at = { x, y, r }; g0 = same; } }
      if (!at) for (const g of gi.grids) { if (!ok.includes(g.name)) continue; const p = findSpot(v.items, root, g, it._tpl); if (p) { at = p; g0 = g; break; } }
      if (!at) { miss++; continue; }
      const rest = dropTree(oldItems, it._id);
      v.items.push(Object.assign({}, it, { parentId: root._id, slotId: g0.name, location: at }));
      for (const x of oldItems) if (x !== it && !rest.includes(x)) v.items.push(Object.assign({}, x));
    }
    done(setId);
    const why = [miss && fmt(tr(T('새 칸에 자리가 모자라 안에 든 물건 {n}개를 뺐습니다', '{n} item(s) did not fit in the new container and were removed')), { n: miss }),
      kind && fmt(tr(T('새 칸이 받지 않는 종류라 {n}개를 뺐습니다', '{n} item(s) were removed because the new container does not take them')), { n: kind })].filter(Boolean);
    if (why.length) H.toast(why.join(' · '));
  }

  /* ---------- 게임 기본 프리셋(완성형) ---------- */
  // 서버 presets: 뿌리 tpl → [{_id,_tpl,parentId,slotId}] (뿌리는 parentId 없음). 모르는 것은 null로 기억해 다시 묻지 않는다.
  ui.presets = {}; let presetQ = null;
  async function fetchPresets(ids) {
    const want = [...new Set(ids)].filter(id => id && !(id in ui.presets)).slice(0, 300); if (!want.length) return;
    for (const id of want) ui.presets[id] = undefined;
    let r = null; try { r = await apiQuiet('presets', { ids: want }); } catch (_) { }
    const trees = r && !r.error && r.trees && typeof r.trees === 'object' ? r.trees : {};
    for (const id of want) ui.presets[id] = Array.isArray(trees[id]) && trees[id].length ? trees[id] : null;
  }
  function wantPresets(ids) {
    for (const id of ids) if (id && !(id in ui.presets)) (presetQ = presetQ || new Set()).add(id);
    if (!presetQ || presetQ.going) return;
    const q = presetQ; q.going = true;
    Promise.resolve().then(async () => { presetQ = null; await fetchPresets([...q]); if (isOpen()) H.rerender(); });
  }
  const treeOf = id => { const t = ui.presets[id]; return t ? t.map(i => i.parentId ? { _id: i._id, _tpl: i._tpl, parentId: i.parentId, slotId: i.slotId } : { _id: i._id, _tpl: i._tpl }) : null; };
  // 카드·목록 그림: 프리셋을 알면 완성형, 묻는 중이면 자리만(맨몸 그림을 먼저 그리지 않게)
  const cardPhoto = (id, cls) => { if (!(id in ui.presets) || ui.presets[id] === undefined) { wantPresets([id]); return ui.photo.on ? `<span class="at-ph ${cls} wait" aria-hidden="true"></span>` : ''; } return photo(treeOf(id) || one(id), cls); };

  /* ---------- 같이 못 입는 장비 ---------- */
  // 서버 clash: 이 칸 후보 중 지금 세트의 다른 칸과 충돌하는 것 → 상대 tpl. 세트가 바뀌면(서명) 다시 묻는다. 허용 스위치가 켜졌으면 묻지 않음.
  ui.clash = { sig: '', bad: null };
  function clashMap(s, k) {
    if (!s || !k || peek().allowClash || WEAPON.has(k) || k === 'Pockets' || !ui.cat) return null;
    const sig = s.id + '|' + k + '|' + JSON.stringify(s.slots || {});
    if (ui.clash.sig !== sig) {
      ui.clash = { sig, bad: null };
      const ids = ui.cat.filter(x => (x.equipmentSlots || []).includes(k)).map(x => x.id).slice(0, 2000);
      Promise.resolve(apiQuiet('clash', { set: s, slot: k, ids })).then(r => {
        if (ui.clash.sig !== sig) return;
        ui.clash.bad = r && !r.error && r.bad && typeof r.bad === 'object' ? r.bad : {};
        wantBriefs(Object.values(ui.clash.bad)); if (isOpen()) H.rerender();
      }, () => { });
    }
    return ui.clash.bad;
  }
  // 7차 후기: 부품끼리는 {att: tpl} — '같이 못 다는 부품'
  const clashText = w => w && w.txt ? w.txt : w && w.att ? fmt(tr(T('{n}와(과) 같이 못 다는 부품', 'Cannot be fitted with {n}')), { n: bname(w.att) }) : fmt(tr(T('{n}와(과) 같이 못 입음', 'Cannot be worn with {n}')), { n: bname(w) });

  /* ---------- 칸 후보 여러 개 + 확률 ---------- */
  // 칸 값 {items, w, alt:[{items, w}]}. 지금 편집하는 후보가 늘 items(맨 앞) — 다른 후보를 누르면 서로 바꿔 끼운다.
  // Gravity는 맨 앞과 후보를 가중치로만 고르므로(LoadoutSet.Resolve) 바꿔 끼워도 뜻이 같다.
  const reId = items => { const m = new Map(items.map(it => [it._id, newId()])); return items.map(it => Object.assign(JSON.parse(JSON.stringify(it)), { _id: m.get(it._id), parentId: it.parentId && m.has(it.parentId) ? m.get(it.parentId) : it.parentId })); };
  // 후보마다 따로 갖는 것(2.0.8): 이름, 탄·탄창 지정(없으면 세트의 "탄·약·수류탄"을 따르고, 빈 글자면 "세트 그대로")
  const ALT_KEYS = ['name', 'ammo', 'mag', 'parts'], ALT_MAX = 8;
  // 2.0.9: parts 'gravity' = 이 총(후보)의 부착물은 봇마다 Gravity가 고른다. 없으면 정한 그대로.
  const freeParts = v => !!v && v.parts === 'gravity';
  const partsBar = v => `<div class="at-parts-mode"><div class="at-sub-h">${esc(tr(T('부착물', 'Attachments')))}</div><div class="at-seg" role="group"><button data-at="gparts|fixed" aria-pressed="${!freeParts(v)}">${esc(tr(T('정한 그대로', 'As built')))}</button><button data-at="gparts|gravity" aria-pressed="${freeParts(v)}">${esc(tr(T('Gravity가 고름', 'Gravity picks')))}</button></div>${freeParts(v) ? `<p class="at-hint">${esc(tr(T('총은 이 총이고 부착물과 탄창은 봇마다 티어에 맞게 다르게 나옵니다. 탄·약·수류탄에서 탄창을 직접 고르면 그 탄창을 씁니다. 아래 부착물은 "정한 그대로"로 돌리면 다시 쓰입니다. Gravity 장비를 끈 봇에게는 정한 그대로 나옵니다.', 'The gun stays the same, while attachments and the magazine differ for each bot to match its tier. A magazine you choose under Ammo, meds, grenades is kept. The attachments below are used again when you switch back to "As built". Bots with Gravity gear turned off get the gun as built.')))}</p>` : ''}</div>`;
  const altOf = v => { const o = { items: v.items, w: wOf(v) }; for (const f of ALT_KEYS) if (v[f] != null) o[f] = v[f]; return o; };
  const altInto = (v, o) => { v.items = o.items; v.w = wOf(o); for (const f of ALT_KEYS) if (o[f] != null) v[f] = o[f]; else delete v[f]; };
  function altBar(v, k) {
    const alts = Array.isArray(v.alt) ? v.alt : [], all = [v].concat(alts);
    // 줄마다: 사진 + 이름(누르면 그 후보를 편집) + 값 슬라이더(0~100, 서로 깎이지 않음) + 실제 %. 지금 편집 중인 줄은 이름을 고칠 수 있다.
    const rows = all.map((x, i) => {
      const gun = x.items && x.items[0] ? bname(x.items[0]._tpl) : '?', nm = x.name || gun, pic = x.items && x.items[0] ? miniPic(x.items, x.name ? x.name : '', '') : '';
      const head = i === 0 ? `${pic}<input class="at-alt-name" value="${esc(x.name || '')}" placeholder="${esc(gun)}" maxlength="40" data-at-in="altname" title="${esc(gun + ' — ' + tr(T('지금 편집 중', 'editing now')))}" aria-label="${esc(tr(T('이 후보 이름', 'Name of this choice')))}">`
        : `<button class="at-alt-n" data-at="alt|${i}" title="${esc(nm + ' — ' + tr(T('눌러서 이 후보 편집', 'click to edit this choice')))}">${pic}<span class="at-alt-t"><b>${esc(nm)}</b>${x.name ? `<small>${esc(gun)}</small>` : ''}${freeParts(x) ? `<small>${esc(tr(T('부착물은 Gravity가 고름', 'Gravity picks attachments')))}</small>` : ''}</span></button>`;
      return `<div class="at-alt${i === 0 ? ' cur' : ''}">${head}${slider('altw|' + i, wOf(x), fmt(tr(T('{n} 값', '{n} value')), { n: nm }), realPct(all, i))}</div>`;
    }).join('');
    return `<div class="at-sub-h">${esc(tr(T('후보 (봇마다 확률로 하나)', 'Choices (each bot gets one by chance)')))}</div>${alts.length ? `<div class="at-alt-list">${rows}</div>` : ''}<div class="at-alts">
      ${alts.length < ALT_MAX ? btn('altadd', esc(tr(T('지금 것 복사해 추가', 'Add a copy of this'))), 'link') + btn('altfrom|' + k, esc(tr(T('다른 세트에서 가져오기', 'Take from another set'))), 'link') : ''}${alts.length ? btn('altdel', esc(tr(T('이 후보 지우기', 'Delete this choice'))), 'link') : ''}</div>`;
  }
  function altAct(a, x) {
    const s = curEdit(), v = slotVal(s, ui.slot); if (!v || !Array.isArray(v.items)) return;
    if (a === 'altadd' && Array.isArray(v.alt) && v.alt.length >= ALT_MAX) return;
    if (a !== 'altadd' && !(Array.isArray(v.alt) && v.alt[a === 'alt' ? +x - 1 : 0])) return;
    snapshot(v); const alts = Array.isArray(v.alt) ? v.alt : (v.alt = []);
    if (a === 'altadd') { if (v.w == null) v.w = 100; alts.unshift(altOf(v)); v.items = reId(v.items); delete v.name; } // 새 후보는 복사한 것과 같은 값(서로 깎이지 않음)
    else if (a === 'alt') { const o = alts[+x - 1]; alts[+x - 1] = altOf(v); altInto(v, o); }
    else { const nm = v.name || bname(v.items[0]._tpl); altInto(v, alts.shift()); undoMsg(fmt(tr(T('후보를 지웠습니다: {n}', 'Choice deleted: {n}')), { n: nm })); }
    if (!alts.length) { delete v.alt; delete v.w; }
    ui.gsel = null; if (ui.slot === 'ArmBand') ui.belt = isBeltVal(v);
    return done(s.id);
  }

  /* ---------- 다른 세트에서 후보 가져오기(2.0.8) ---------- */
  // 복사로 넣는다: 원래 세트를 고치거나 지워도 바뀌지 않고, 나눔 코드·장비 프리셋에도 그대로 담긴다. 주무기 1·2는 서로 받는다.
  const PRIMARY = ['FirstPrimaryWeapon', 'SecondPrimaryWeapon'];
  const altFromSlots = k => PRIMARY.includes(k) ? [k].concat(PRIMARY.filter(x => x !== k)) : [k];
  // 예비 탄창 줄이 저절로 만든 물건(mr)은 원래 세트의 총에 맞춘 것이라 가져오지 않는다
  const noAuto = items => { let l = items; for (const it of items) if (it.mr && l.includes(it)) l = dropTree(l, it._id); return l; };
  // 똑같은 조립인지: 번호·순서와 상관없이 아이템·자리·안에 든 위치·개수로 비교
  function treeSig(items0) {
    const items = noAuto(items0), kids = {}, num = x => +x || 0;
    for (const it of items.slice(1)) (kids[it.parentId] = kids[it.parentId] || []).push(it);
    const of = (it, d) => String(it._tpl).toLowerCase() + (it.location ? `@${num(it.location.x)},${num(it.location.y)},${rotOf(it.location)}` : '') + (it.upd && it.upd.StackObjectsCount ? '*' + it.upd.StackObjectsCount : '')
      + (d < 32 && kids[it._id] ? '(' + kids[it._id].map(c => (c.slotId || '') + '=' + of(c, d + 1)).sort().join(',') + ')' : '');
    return items.length ? of(items[0], 0) : '';
  }
  // 이 칸에 넣을 수 있는 다른 세트의 것: 고정한 것과 그 후보 전부. from = 그 세트만.
  function altSources(k, from) {
    const me = (cur() || {}).id, out = [];
    for (const s2 of sets()) {
      if (!s2 || s2.id === me || (from && s2.id !== from)) continue;
      for (const sk of altFromSlots(k)) { const v2 = slotVal(s2, sk); if (modeOf(v2) !== 'fixed') continue;
        [v2].concat(Array.isArray(v2.alt) ? v2.alt : []).forEach((x, i) => { if (x && Array.isArray(x.items) && x.items[0]) out.push({ id: `${s2.id}::${sk}::${i}`, s2, sk, i, x }); }); }
    }
    return out;
  }
  const altHas = (v, x) => { if (modeOf(v) !== 'fixed') return false; const sig = treeSig(x.items); return [v].concat(Array.isArray(v.alt) ? v.alt : []).some(o => o && Array.isArray(o.items) && treeSig(o.items) === sig); };
  // 넣기. 돌려주는 값: 새 뿌리 번호, 또는 못 넣은 까닭 'same'·'full'
  function altTake(k, src) {
    const s = curEdit(); s.slots = s.slots || {}; let v = s.slots[k]; const fixed = modeOf(v) === 'fixed';
    if (altHas(v, src.x)) return 'same';
    if (fixed && Array.isArray(v.alt) && v.alt.length >= ALT_MAX) return 'full';
    const o = { items: reId(noAuto(src.x.items)), name: String(src.x.name || sName(src.s2)).slice(0, 40) };
    if (WEAPON.has(k) && freeParts(src.x)) o.parts = 'gravity';
    if (WEAPON.has(k)) {
      // 원래 세트에서 고른 탄·탄창. 그 세트가 "세트에서 자동"이면: 여기도 자동이면 그대로 두고(총에서 다시 읽음), 아니면 총에 든 것을 적는다
      const c2 = src.s2.contents, man = !!c2 && typeof c2 === 'object', root = src.x.items[0]._id, find = f => (src.x.items.find(f) || {})._tpl || '';
      const own = (f, g, inGun) => { if (src.x[f] != null) o[f] = src.x[f]; else if (man) o[f] = (c2[g] || {})[src.sk] || ''; else if (s.contents) o[f] = inGun(); };
      own('ammo', 'ammo', () => find(i => /^patron_in_weapon/i.test(i.slotId || '')) || find(i => /^(cartridges|camora)/i.test(i.slotId || '')));
      own('mag', 'mags', () => find(i => i.parentId === root && i.slotId === 'mod_magazine'));
    }
    snapshot(v, k);
    if (fixed) { if (v.w == null) v.w = 100; (Array.isArray(v.alt) ? v.alt : (v.alt = [])).push(Object.assign(o, { w: wOf(v) })); } else s.slots[k] = o;
    // 원래 세트에서 "예외로 쓰기"를 고른 블랙리스트 아이템은 그 허락도 같이 가져온다
    const ok = new Set(src.s2.allowBlocked || []), al = o.items.map(i => i._tpl).filter(t => ok.has(t)); if (al.length) s.allowBlocked = [...new Set((s.allowBlocked || []).concat(al))];
    fx('slot:' + k, 'in'); return o.items[0]._id;
  }
  function pickAltFrom(k, from) {
    const src = altSources(k, from); if (!src.length) return H.toast(fmt(tr(T('다른 세트에 고정한 {s}이(가) 없습니다', 'No other set has a fixed {s}')), { s: slotTitle(k, slotVal(cur(), k)) }));
    wantBriefs(src.map(e => e.x.items[0]._tpl));
    const setId = cur().id, before = slotVal(cur(), k), got = new Map(), val = () => slotVal(edit().sets.find(x => x && x.id === setId), k);
    const isIn = id => { const r = got.get(id), v = val(); return !!r && modeOf(v) === 'fixed' && [v].concat(v.alt || []).some(o => o.items[0]._id === r); };
    const room = () => { const v = val(); return modeOf(v) === 'fixed' ? ALT_MAX - (v.alt || []).length : ALT_MAX + 1; };
    openPicker({ title: fmt(tr(T('{s} 후보 — 다른 세트에서 가져오기', '{s} choices — take from another set')), { s: slotTitle(k, before) }), noMeta: true, multi: true,
      list: () => src.map(e => ({ id: e.id, ko: e.x.name && e.i ? `${sName(e.s2)} · ${e.x.name}` : sName(e.s2), en: e.x.name && e.i ? `${sName(e.s2)} · ${e.x.name}` : sName(e.s2), sub: bname(e.x.items[0]._tpl) })),
      photoOf: id => { const e = src.find(x => x.id === id); return e ? photo(e.x.items, 'card') || '<span class="at-ph card none" aria-hidden="true"></span>' : ''; },
      note: () => fmt(tr(T('남은 자리 {n} · 복사해서 넣으므로 원래 세트를 고쳐도 여기는 바뀌지 않습니다', '{n} place(s) left · added as copies, so editing the other set later does not change them')), { n: room() }),
      isSel: isIn, bad: () => { const v = val(), full = room() <= 0, m = {}; for (const e of src) if (!isIn(e.id)) { if (altHas(v, e.x)) m[e.id] = { txt: tr(T('이미 있음', 'Already here')) }; else if (full) m[e.id] = { txt: tr(T('자리 없음', 'No place left')) }; } return m; },
      onPick: id => { const s = curEdit(), e = src.find(x => x.id === id); if (!s || s.id !== setId || !e) return;
        if (!isIn(id)) { const r = altTake(k, e); if (r === 'same' || r === 'full') return; got.set(id, r); return done(setId); }
        const v = s.slots[k], r = got.get(id); got.delete(id); snapshot(v, k);
        const at = (v.alt || []).findIndex(o => o.items[0]._id === r);
        if (at >= 0) v.alt.splice(at, 1); else if ((v.alt || []).length) altInto(v, v.alt.shift()); else if (before === undefined) delete s.slots[k]; else s.slots[k] = before;
        if (v.alt && !v.alt.length) { delete v.alt; delete v.w; }
        return done(setId); } });
  }
  // 끌어다 놓기: 왼쪽 세트를 장비 칸(또는 오른쪽 후보 상자)에 놓으면 그 세트의 같은 칸을 넣는다. 여러 개면 고르는 창.
  const canDrop = k => !!ui.drag && ui.drag !== (cur() || {}).id && altSources(k, ui.drag).length > 0;
  const dropCls = k => !ui.drag || ui.drag === (cur() || {}).id ? '' : canDrop(k) ? ' at-can' : ' at-cant';
  function altDrop(k, id) {
    const l = altSources(k, id); if (!l.length) return;
    selSlot(k, true); if (l.length > 1) return pickAltFrom(k, id);
    const was = modeOf(slotVal(cur(), k)) === 'fixed', r = altTake(k, l[0]);
    if (r === 'same') { H.toast(tr(T('똑같은 것이 이미 후보에 있습니다', 'The same build is already a choice'))); return H.rerender(); }
    if (r === 'full') { H.toast(tr(T('후보는 칸마다 9개까지입니다', 'Up to 9 choices per slot'))); return H.rerender(); }
    selSlot(k, true); undoMsg(fmt(tr(was ? T('{s} 후보로 넣었습니다: {n}', 'Added as a {s} choice: {n}') : T('{s}에 넣었습니다: {n}', 'Put in {s}: {n}')), { s: slotTitle(k, slotVal(cur(), k)), n: sName(l[0].s2) }));
    return done(cur().id);
  }

  /* ---------- 부착물 나무 ---------- */
  // 자리 자료는 서버 slots?tpl= (게임 템플릿 _props.Slots, 분류는 펼친 후보). 아이템마다 한 번 묻고 기억.
  ui.slotInfo = {}; ui.briefs = {};
  async function loadSlots(tpl) {
    if (!tpl || ui.slotInfo[tpl]) return;
    ui.slotInfo[tpl] = { loading: true, slots: [] };
    let r = null; try { r = await apiQuiet('slots?tpl=' + encodeURIComponent(tpl)); } catch (_) { }
    ui.slotInfo[tpl] = r && !r.error && Array.isArray(r.slots) ? { slots: r.slots } : { slots: [], failed: true };
    if (r && r.items && typeof r.items === 'object') Object.assign(ui.briefs, r.items);
    // 7차 후기: 같이 못 다는 부품(게임 ConflictingItems) — 후보마다 + 이 아이템 자신
    if (r && r.cx && typeof r.cx === 'object') for (const [id, l] of Object.entries(r.cx)) if (Array.isArray(l)) ui.cx[id] = l;
    if (r && Array.isArray(r.self)) ui.cx[tpl] = r.self;
    H.rerender();
  }
  // 두 부품이 같이 못 다는지(어느 쪽 목록에든 있으면). items 중 skip(바뀔 자리 아래) 밖에서 tpl과 부딪히는 첫 부품 tpl.
  ui.cx = {};
  const cxHas = (a, b) => { const l = ui.cx[a]; return !!(l && l.some(x => String(x).toLowerCase() === String(b).toLowerCase())); };
  const partClash = (items, tpl, skip) => { for (const o of items) if (!o.location && !(skip && skip.has(o._id)) && (cxHas(tpl, o._tpl) || cxHas(o._tpl, tpl))) return o._tpl; return ''; };
  const subIds = (items, id) => { const keep = new Set(dropTree(items, id).map(x => x._id)); return new Set(items.filter(x => !keep.has(x._id)).map(x => x._id)); };
  const bname = tpl => { const b = ui.briefs[tpl]; return b ? tr(T(b.ko || b.en || tpl, b.en || b.ko || tpl)) : name(tpl); };
  // 탄 고르기: 이름 뒤에 관통·피해(탄 표)
  const ammoLabel = tpl => { const b = ui.briefs[tpl]; return b && +b.pen > 0 ? `${bname(tpl)} (${fmt(tr(T('관통 {p} · 피해 {d}', 'pen {p} · dmg {d}')), { p: +b.pen, d: Math.round(+b.dmg || 0) })})` : bname(tpl); };
  // 자리 이름(mod_scope_000 등)을 사람 말로. 모르는 이름은 그대로.
  const SLOT_WORDS = [['mod_scope', T('조준경', 'Scope')], ['mod_magazine', T('탄창', 'Magazine')], ['mod_muzzle', T('총구', 'Muzzle')], ['mod_barrel', T('총열', 'Barrel')],
    ['mod_handguard', T('핸드가드', 'Handguard')], ['mod_stock', T('개머리판', 'Stock')], ['mod_pistol_grip', T('손잡이', 'Pistol grip')], ['mod_pistolgrip', T('손잡이', 'Pistol grip')], ['mod_trigger', T('방아쇠', 'Trigger')], ['mod_hammer', T('공이치기', 'Hammer')], ['mod_catch', T('멈치', 'Catch')], ['mod_mount', T('마운트', 'Mount')],
    ['mod_sight_front', T('가늠쇠', 'Front sight')], ['mod_sight_rear', T('가늠자', 'Rear sight')], ['mod_tactical', T('전술 장치', 'Tactical device')],
    ['mod_foregrip', T('앞손잡이', 'Foregrip')], ['mod_reciever', T('리시버', 'Receiver')], ['mod_charge', T('장전 손잡이', 'Charging handle')], ['mod_gas_block', T('가스 블록', 'Gas block')],
    ['mod_launcher', T('유탄 발사기', 'Launcher')], ['mod_nvg', T('야간 장비 자리', 'NVG mount')], ['mod_equipment', T('장비', 'Equipment')], ['mod_flashlight', T('손전등', 'Flashlight')], ['mod_bipod', T('양각대', 'Bipod')],
    ['front_plate', T('앞 방탄판', 'Front plate')], ['back_plate', T('뒤 방탄판', 'Back plate')], ['left_side_plate', T('왼쪽 방탄판', 'Left plate')], ['right_side_plate', T('오른쪽 방탄판', 'Right plate')],
    ['soft_armor', T('연질 방탄', 'Soft armor')], ['specialslot', T('특수 자리', 'Special slot')], ['helmet_', T('헬멧 방탄', 'Helmet armor')], ['collar', T('목 보호', 'Collar')], ['shoulder', T('어깨 보호', 'Shoulder')], ['groin', T('사타구니 보호', 'Groin')], ['cartridges', T('탄', 'Rounds')], ['patron_in_weapon', T('약실', 'Chamber')]];
  const PART_WORDS = { top: T('위', 'top'), back: T('뒤', 'back'), ears: T('귀', 'ears'), eyes: T('눈', 'eyes'), jaw: T('턱', 'jaw'), nape: T('목덜미', 'nape'),
    front: T('앞', 'front'), left: T('왼쪽', 'left'), right: T('오른쪽', 'right'), collar: T('목', 'collar'), groin: T('사타구니', 'groin'), side: T('옆', 'side'), l: T('왼쪽', 'left'), r: T('오른쪽', 'right') };
  const slotLabel = n => {
    const s = String(n || ''), l = s.toLowerCase(), w = SLOT_WORDS.find(([p]) => l.startsWith(p)); if (!w) return s;
    const rest = s.slice(w[0].length).replace(/^_+/, '').split('_').filter(Boolean).map(x => PART_WORDS[x.toLowerCase()] ? tr(PART_WORDS[x.toLowerCase()]) : x).join(' ');
    return tr(w[1]) + (rest ? ' ' + rest : '');
  };
  // 새 아이템을 고르면 필수 자리(헬멧·방탄복 기본 방탄 부품, 총의 필수 부품)를 첫 후보로 채운다 — 비우면 봇 장비가 제 구실을 못 함.
  // 자리 자료를 기다려 3단계까지. 그사이 사용자가 바꿨으면(그 아이템이 없으면) 그만둔다.
  async function fillRequired(setId, k, itemId, depth = 0) {
    if (depth > 3) return;
    const find = () => { const se = edit().sets.find(x => x && x.id === setId), v = slotVal(se, k); return v && Array.isArray(v.items) ? { se, v } : null; };
    let f = find(); const it = f && f.v.items.find(x => x._id === itemId); if (!it) return;
    await loadSlots(it._tpl);
    for (let n = 0; n < 40 && ui.slotInfo[it._tpl] && ui.slotInfo[it._tpl].loading; n++) await new Promise(r => setTimeout(r, 50));
    const info = ui.slotInfo[it._tpl]; f = find(); if (!info || !f || !f.v.items.some(x => x._id === itemId)) return;
    const added = [];
    for (const sl of info.slots) if (sl.required && (sl.candidates || []).length && !f.v.items.some(x => x.parentId === itemId && x.slotId === sl.name)) {
      const c = { _id: newId(), _tpl: sl.candidates[0], parentId: itemId, slotId: sl.name }; f.v.items.push(c); added.push(c._id);
    }
    if (added.length) done(setId);
    for (const id of added) await fillRequired(setId, k, id, depth + 1);
  }
  // 한 아이템 아래 부품을 그 아래까지 다 뺀 목록
  function dropTree(items, id) {
    const gone = new Set([id]);
    for (let grew = true, n = 0; grew && n < 50; n++) { grew = false; for (const it of items) if (it.parentId && gone.has(it.parentId) && !gone.has(it._id)) { gone.add(it._id); grew = true; } }
    return items.filter(it => !gone.has(it._id));
  }
  // 12-14 후기: 방탄복·헬멧에 기본으로 든 연질 방탄(앞·뒤·옆·목·어깨·사타구니, 헬멧 윗면·뒤·귀 등) — 판이 아닌 방탄 부품
  const SOFT_RX = /^(soft_armor|collar|shoulder|groin|helmet_)/i; // helmet_nape 등 헬멧 방탄 자리 전부(7차: 부속품 줄에서 빼려고 넓힘)
  const isSoft = it => !!(it && it.parentId && !/plate/i.test(it.slotId || '') && SOFT_RX.test(it.slotId || ''));
  const softSum = l => { const n = [...new Set(l.map(it => bname(it._tpl)))]; return fmt(tr(T('{n}개', '{n}')), { n: l.length }) + ' · ' + (n.length > 2 ? n.slice(0, 2).join(', ') + '…' : n.join(', ')); };
  // 부품·물건 하나와 그 아래를 뺀다(카드의 X, 나무의 빼기). 되돌리기 알림을 함께 띄운다.
  function removePart(k, id) {
    const s = curEdit(), v = slotVal(s, k), it = v && Array.isArray(v.items) && id && id !== v.items[0]._id ? v.items.find(x => x._id === id) : null; if (!it) return;
    const left = dropTree(v.items, id), more = v.items.filter(x => x !== it && !left.includes(x) && !/^(cartridges|patron_in_weapon|camora)/i.test(x.slotId || '')).length;
    snapshot(v, k); v.items = left; if (ui.gsel && !left.some(x => x._id === ui.gsel)) ui.gsel = null;
    undoMsg(fmt(tr(more ? T('뺐습니다: {n} 외 달린 부품 {m}개', 'Removed {n} and {m} part(s) on it') : T('뺐습니다: {n}', 'Removed {n}')), { n: bname(it._tpl), m: more }));
    return done(s.id);
  }
  function attTree(items) {
    const kidsOf = new Map(), parents = []; ui.attFold = ui.attFold || new Set();
    let softH = ''; const softL = [];
    for (const it of items) if (it && it.parentId) { if (!kidsOf.has(it.parentId)) kidsOf.set(it.parentId, []); kidsOf.get(it.parentId).push(it); }
    const rows = (it, depth) => {
      if (!it || depth > 12) return '';
      const info = ui.slotInfo[it._tpl]; if (!info) loadSlots(it._tpl);
      const kids = kidsOf.get(it._id) || [], known = info ? info.slots : [];
      const sub = c => { const r = rows(c, depth + 1); return r ? `<ul>${r}</ul>` : ''; };
      let h = '';
      for (const sl of known) {
        const ch = kids.find(c => c.slotId === sl.name), need = sl.required && !ch, subH = ch ? sub(ch) : '', folded = !!subH && ui.attFold.has(ch._id);
        const cw = ch ? partClash(items, ch._tpl, new Set([ch._id])) : ''; // 7차 후기: 이미 같이 못 다는 부품이 함께 있음
        if (subH) parents.push(ch._id);
        const li = `<li class="at-att${need ? ' need' : ''}${cw ? ' clash' : ''}"><div class="at-att-r">${subH ? `<button class="at-att-f" data-at="attf|${esc(ch._id)}" aria-expanded="${!folded}" aria-label="${esc(tr(folded ? T('펼치기', 'Expand') : T('접기', 'Collapse')))}"><i class="at-chev" aria-hidden="true"></i></button>` : '<i class="at-att-f0" aria-hidden="true"></i>'}<span class="at-att-s">${esc(slotLabel(sl.name))}</span><b>${ch ? esc(bname(ch._tpl)) : esc(tr(need ? T('비어 있음 — 필수 자리', 'Empty — required') : T('비어 있음', 'Empty')))}</b>${cw ? `<em class="at-att-x">${esc(clashText({ att: cw }))}</em>` : ''}`
          + `${(sl.candidates || []).length ? btn('att|' + it._id + '|' + sl.name, esc(tr(ch ? T('바꾸기', 'Change') : T('넣기', 'Add'))), 'link') : ''}${ch ? btn('attx|' + ch._id, esc(tr(T('빼기', 'Remove'))), 'link') : ''}</div>${folded ? '' : subH}</li>`;
        if (depth === 0 && ch && isSoft(ch)) { softH += li; softL.push(ch); } else h += li;
      }
      for (const c of kids) if (!c.location && !known.some(sl => sl.name === c.slotId))
        h += `<li class="at-att"><div class="at-att-r"><i class="at-att-f0" aria-hidden="true"></i><span class="at-att-s">${esc(slotLabel(c.slotId))}</span><b>${esc(bname(c._tpl))}</b>${btn('attx|' + c._id, esc(tr(T('빼기', 'Remove'))), 'link')}</div>${sub(c)}</li>`;
      return h;
    };
    const root = items[0], info = root && ui.slotInfo[root._tpl];
    let body = rows(root, 0);
    if (softL.length) body += `<li class="at-att at-softg"><div class="at-att-r"><button class="at-att-f" data-at="attsoft" aria-expanded="${!!ui.softAtt}" aria-label="${esc(tr(ui.softAtt ? T('접기', 'Collapse') : T('펼치기', 'Expand')))}"><i class="at-chev" aria-hidden="true"></i></button><span class="at-att-s">${esc(tr(T('기본 연질 방탄', 'Built-in soft armor')))}</span><b>${esc(softSum(softL))}</b></div>${ui.softAtt ? `<ul>${softH}</ul>` : ''}</li>`;
    if (!body) return info && info.loading ? `<p class="at-muted">${esc(tr(T('부착 자리를 불러오는 중…', 'Loading attachment slots…')))}</p>` : '';
    const need = body.includes('at-att need') ? `<div class="at-pickbar">${btn('attfill', esc(tr(T('필수 자리 채우기', 'Fill required slots'))))}<span class="at-muted">${esc(tr(T('빈 필수 자리에 기본 부품', 'Default part in each empty required slot')))}</span></div>` : '';
    ui.attParents = parents;
    const all = parents.length ? `<span class="at-att-all">${btn('attall|0', esc(tr(T('모두 접기', 'Collapse all'))), 'link')}${btn('attall|1', esc(tr(T('모두 펼치기', 'Expand all'))), 'link')}</span>` : '';
    return `<div class="at-sub-h at-att-h">${esc(tr(T('부착물', 'Attachments')))}${all}</div><ul class="at-tree">${body}</ul>${need}`;
  }
  // 팝업 카드 목록: 서버 짧은 정보(이름·가격·출처) + 카탈로그에 있으면 티어·방탄 등급
  function entriesFor(ids) {
    const catMap = new Map((ui.cat || []).map(x => [x.id, x]));
    return (ids || []).map(id => { const c = catMap.get(id), b = ui.briefs[id] || {}; const src = b.source || (c && c.source) || 'vanilla';
      return { id, ko: b.ko || (c && c.ko) || '', en: b.en || (c && c.en) || '', price: b.price != null ? b.price : c ? c.price : 0, mod: src !== 'vanilla', source: src,
        autoTier: c ? c.autoTier : 0, manualTier: c ? c.manualTier : null, armorClass: c ? c.armorClass : 0, kind: b.kind || (c ? CAT_KIND[c.cat] : '') || '' }; });
  }
  function pickAtt(parentId, slotName) {
    const s = cur(), v = slotVal(s, ui.slot); if (!v || !Array.isArray(v.items)) return;
    const par = v.items.find(x => x._id === parentId), info = par && ui.slotInfo[par._tpl], sl = info && info.slots.find(x => x.name === slotName);
    if (!sl) return;
    const list = entriesFor(sl.candidates);
    const curKid = v.items.find(x => x.parentId === parentId && x.slotId === slotName);
    // 7차 후기: 지금 세트의 다른 부품과 같이 못 다는 후보는 못 고름(이 자리에 있던 것과 그 아래는 바뀌므로 빼고 따짐)
    const skip = curKid ? subIds(v.items, curKid._id) : null, bad = {};
    for (const id of sl.candidates || []) { const w = partClash(v.items, id, skip); if (w) bad[id] = { att: w }; }
    // 8차: 장비 부속품(헬멧 얼굴 가리개 등)이 다른 칸(안경·마스크·헤드셋)을 막는 것도 — 서버 충돌 검사(입는 제한)로 흐리게
    const k0 = ui.slot, cands = (sl.candidates || []).slice(0, 2000);
    if (!WEAPON.has(k0) && cands.length && !peek().allowClash) Promise.resolve(apiQuiet('clash', { set: s, slot: k0, ids: cands })).then(r => {
      if (ui.pk !== po || !r || r.error || !r.bad || typeof r.bad !== 'object') return;
      const add = Object.entries(r.bad).filter(([id, t]) => t && !(po.bad && po.bad[id])); if (!add.length) return;
      po.bad = Object.assign({}, po.bad || {}, Object.fromEntries(add)); wantBriefs(add.map(([, t]) => t)); H.rerender();
    }, () => { });
    const po = { title: `${bname(par._tpl)} · ${slotLabel(slotName)}`, cur: curKid ? curKid._tpl : '', list, bad: Object.keys(bad).length ? bad : null,
      onPick: id => { const se = curEdit(), ve = slotVal(se, ui.slot); if (!ve || !Array.isArray(ve.items)) return;
        const old = ve.items.find(x => x.parentId === parentId && x.slotId === slotName); snapshot(ve);
        // 8차: 바꾸기 전 옛 부품 아래 것(탄 등 location 있는 것 빼고) — 새 부품에 같은 자리가 있으면 옮겨 담
        const left = old ? dropTree(ve.items, old._id) : ve.items;
        const moved = old ? ve.items.filter(x => x !== old && !left.includes(x) && !x.location) : [];
        if (old) ve.items = dropTree(ve.items, old._id);
        if (/plate/i.test(slotName)) fx('plate:' + slotName, 'in');
        const c = { _id: newId(), _tpl: id, parentId, slotId: slotName }, k = ui.slot; ve.items.push(c); done(se.id);
        Promise.resolve(old && moved.length ? carryKids(se.id, k, c._id, old._id, moved) : null).then(() => fillRequired(se.id, k, c._id)); } };
    openPicker(po);
  }
  // 8차: 바꾼 부품 아래에 옛 부품의 아래 것을 옮겨 담음 — 새 부품에 같은 자리가 있고, 그 후보에 들고, 비어 있고, 같이 못 다는 부품이 없을 때만(그 아래까지 통째로)
  async function carryKids(setId, k, newPart, oldPart, moved) {
    const find = () => { const se = edit().sets.find(x => x && x.id === setId), v = slotVal(se, k); return v && Array.isArray(v.items) ? { se, v } : null; };
    let f = find(); const it = f && f.v.items.find(x => x._id === newPart); if (!it) return;
    await loadSlots(it._tpl);
    for (let n = 0; n < 40 && ui.slotInfo[it._tpl] && ui.slotInfo[it._tpl].loading; n++) await new Promise(r => setTimeout(r, 50));
    const info = ui.slotInfo[it._tpl]; f = find(); if (!info || !f || !f.v.items.some(x => x._id === newPart)) return;
    let n = 0;
    for (const ch of moved.filter(x => x.parentId === oldPart)) {
      const sl = (info.slots || []).find(s => s.name === ch.slotId);
      if (!sl || !(sl.candidates || []).includes(ch._tpl) || f.v.items.some(x => x.parentId === newPart && x.slotId === sl.name)) continue;
      const rest = dropTree(moved, ch._id), sub = [ch].concat(moved.filter(x => x !== ch && !rest.includes(x)));
      if (sub.some(x => partClash(f.v.items, x._tpl))) continue;
      for (const x of sub) f.v.items.push(x === ch ? Object.assign({}, x, { parentId: newPart }) : Object.assign({}, x));
      n++;
    }
    if (n) done(setId);
  }

  /* ---------- 조끼·가방·벨트 2D 격자 ---------- */
  // 격자 있는 모든 칸(조끼·가방·완장 벨트 등 — 칸 이름을 박지 않음). 놓은 물건 = {parentId: 뿌리, slotId: 격자 이름, location:{x,y,r}}.
  // Gravity가 봇에게 이 위치 그대로 넣는다(겹치거나 밖이면 그 물건만 빠짐).
  ui.gridInfo = {}; ui.gridItems = {}; ui.gsel = null; ui.undo = [];
  async function loadGrids(tpl) {
    if (!tpl || ui.gridInfo[tpl]) return;
    ui.gridInfo[tpl] = { loading: true, grids: [] };
    let r = null; try { r = await apiQuiet('grids?tpl=' + encodeURIComponent(tpl)); } catch (_) { }
    ui.gridInfo[tpl] = r && !r.error && Array.isArray(r.grids) ? { grids: r.grids.filter(g => g && +g.h > 0 && +g.v > 0), layout: r.layout || null } : { grids: [], failed: true };
    H.rerender();
  }
  async function loadGridItems(tpl, g) {
    const key = tpl + '|' + g; if (ui.gridItems[key]) return;
    ui.gridItems[key] = { loading: true, ids: [] };
    let r = null; try { r = await apiQuiet('griditems?tpl=' + encodeURIComponent(tpl) + '&grid=' + encodeURIComponent(g)); } catch (_) { }
    const ok = !!(r && !r.error && r.items && typeof r.items === 'object'), its = ok ? r.items : {}, ids = Object.keys(its);
    Object.assign(ui.briefs, its); ui.gridItems[key] = { ids, set: new Set(ids), big: new Set(ok && Array.isArray(r.big) ? r.big : []), failed: !ok };
    H.rerender();
  }
  // 칸마다 받는 종류(서버가 아이템 자료에서 읽어 준다: grids의 only = {names:[{ko,en}], more}). 아무거나 받는 칸은 null.
  const onlyOf = g => (g && g.only && Array.isArray(g.only.names) && g.only.names.length ? g.only : null);
  const onlyNames = o => o.names.map(n => tr(T(n.ko || n.en, n.en || n.ko))).join(', ') + (+o.more > 0 ? ' ' + fmt(tr(T('외 {n}종', 'and {n} more')), { n: +o.more }) : '');
  const onlyText = o => fmt(tr(T('이 칸에는 {w}만 들어갑니다', 'Only {w} can go in this grid')), { w: onlyNames(o) });
  // 그 칸에 못 넣는 까닭. 넣을 수 있으면(또는 목록을 못 받아 모르면) null — 모를 때는 서버가 봇에게 입힐 때 거른다.
  function whyNot(rootTpl, g, tpl) {
    const gl = ui.gridItems[rootTpl + '|' + g.name]; if (!gl || gl.loading || gl.failed || gl.set.has(tpl)) return null;
    const [w, h] = dimsOf(tpl, 0), o = onlyOf(g);
    if (gl.big.has(tpl) || (!o && !((w <= +g.h && h <= +g.v) || (h <= +g.h && w <= +g.v)))) return tr(T('이 칸보다 큰 물건입니다', 'It is bigger than this grid'));
    return o ? onlyText(o) : tr(T('이 칸에서 막아 둔 종류입니다', 'This grid does not take that kind of item'));
  }
  const rotOf = loc => loc && (loc.r === 1 || loc.r === '1' || String(loc.r).toLowerCase() === 'vertical') ? 1 : 0;
  // 물건 크기(칸): 서버 짧은 정보. 모르면 1×1. 눕히면 가로·세로 바뀜.
  const dimsOf = (tpl, r) => { const b = ui.briefs[tpl], w = Math.max(1, +(b && b.w) || 1), h = Math.max(1, +(b && b.h) || 1); return r ? [h, w] : [w, h]; };
  // (x,y)에 w×h가 들어가는지: 격자 안 + 다른 물건과 안 겹침(skip = 옮기는 물건 자신)
  function fits(items, root, g, x, y, w, h, skip) {
    if (x < 0 || y < 0 || x + w > +g.h || y + h > +g.v) return false;
    for (const it of items) {
      if (it._id === skip || it.parentId !== root._id || it.slotId !== g.name || !it.location) continue;
      const [iw, ih] = dimsOf(it._tpl, rotOf(it.location)), ix = +it.location.x || 0, iy = +it.location.y || 0;
      if (x < ix + iw && ix < x + w && y < iy + ih && iy < y + h) return false;
    }
    return true;
  }
  // 되돌리기: 칸 값을 통째로(후보·이름·탄 지정까지) 기억한다. slot을 주면(카드에서 고침) 되돌려도 보던 칸을 옮기지 않는다.
  function snapshot(v, slot) { ui.undoBar = null; ui.undo.push({ slot: slot || ui.slot, stay: !!slot, sel: (cur() || {}).id, val: v === undefined ? undefined : JSON.parse(JSON.stringify(v)) }); if (ui.undo.length > 30) ui.undo.shift(); }
  // 방금 한 일 + 되돌리기(10초). 페이지 알림(toast)은 글만 되어 단추를 넣을 수 없다. 사라진 뒤에도 Ctrl+Z는 된다.
  let undoT = 0;
  const closeUndo = () => { ui.undoBar = null; try { const b = document.querySelector('.at-undo'); if (b && b.remove) b.remove(); } catch (_) { } };
  function undoMsg(msg) { ui.undoBar = msg; clearTimeout(undoT); undoT = setTimeout(closeUndo, 10000); }
  const undoBar = () => ui.undoBar && ui.undo.length ? `<div class="at-undo" role="status"><span>${esc(ui.undoBar)}</span>${btn('gundo', esc(tr(T('되돌리기', 'Undo'))))}<button class="at-x" data-at="undox" aria-label="${esc(tr(T('알림 닫기', 'Dismiss')))}">${XSVG}</button></div>` : '';
  // 게임 화면 배치(서버 layout: [{name,x,y}] 칸 단위) → 이름별 자리 + 전체 크기. 격자 이름이 다 맞을 때만.
  function layoutOf(gi) {
    const L = Array.isArray(gi.layout) ? gi.layout : null;
    if (!L || L.length !== gi.grids.length) return null;
    const m = {}; let w = 0, h = 0;
    for (const g of gi.grids) {
      const p = L.find(t => t && t.name === g.name), x = p ? +p.x : NaN, y = p ? +p.y : NaN;
      if (!(x >= 0 && y >= 0 && x < 200 && y < 200)) return null;
      m[g.name] = { x, y }; w = Math.max(w, x + +g.h); h = Math.max(h, y + +g.v);
    }
    m._w = w; m._h = h; return m;
  }
  const gBig = () => { if (ui.gbig == null) ui.gbig = !!lsGet('appletree.gbig', false); return ui.gbig; };
  function gridBoard(items) {
    const root = items[0], gi = root && ui.gridInfo[root._tpl];
    if (!root) return '';
    if (!gi) { loadGrids(root._tpl); return ''; }
    if (!gi.grids.length) return '';
    const lay = layoutOf(gi), picked = ui.gsel && items.find(x => x._id === ui.gsel);
    // 받지 않는 칸에 든 물건(전에 저장한 세트·모드가 칸 제한을 바꾼 경우): 서버 검사 결과로 빨갛게
    const wrong = new Set(((ui.checks[ui.sel] || {}).notes || []).filter(n => n.startsWith('grid:')).map(n => n.split(':')[2]));
    const lims = []; // 제한 종류마다 색 하나 — 아래 설명 줄과 같은 색
    const boxes = gi.grids.map(g => {
      const only = onlyOf(g), ow = only && onlyNames(only); let li = 0;
      if (only) { let l = lims.find(x => x.w === ow); if (!l) lims.push(l = { w: ow, n: 0 }); l.n++; li = lims.indexOf(l) % 4 + 1; }
      const no = picked && whyNot(root._tpl, g, picked._tpl);
      if (!ui.gridItems[root._tpl + '|' + g.name]) loadGridItems(root._tpl, g.name);
      let cells = '';
      for (let y = 0; y < +g.v; y++) for (let x = 0; x < +g.h; x++) cells += `<button class="at-gc" data-at="gcell|${esc(g.name)}|${x}|${y}" aria-label="${esc(fmt(tr(T('칸 {x},{y}', 'Cell {x},{y}')), { x: x + 1, y: y + 1 }))}"></button>`;
      const placed = items.filter(it => it.parentId === root._id && it.slotId === g.name && it.location).map(it => {
        const r = rotOf(it.location), [w, h] = dimsOf(it._tpl, r), x = +it.location.x || 0, y = +it.location.y || 0;
        return `<button class="at-gi${ui.gsel === it._id ? ' sel' : ''}${wrong.has(it._id) ? ' wrong' : ''}" data-at="gsel|${esc(it._id)}" draggable="true"${fxAttr('gi:' + it._id)} style="left:calc(${x} * var(--gc));top:calc(${y} * var(--gc));width:calc(${w} * var(--gc));height:calc(${h} * var(--gc))" title="${esc(bname(it._tpl))}">${photo(items.filter(c => c._id === it._id || c.parentId === it._id).map(c => c._id === it._id ? { _id: 'r', _tpl: c._tpl } : c), 'grid')}<span>${esc(bname(it._tpl))}</span></button>`;
      }).join('');
      const label = esc(fmt(tr(T('칸 {n} · {w}×{h}', 'Grid {n} · {w}×{h}')), { n: g.name, w: g.h, h: g.v })), tip = only ? `${label} — ${esc(onlyText(only))}` : label;
      const grid = `<div class="at-grid${li ? ' lim lim' + li : ''}${no ? ' no' : ''}" style="grid-template-columns:repeat(${+g.h}, var(--gc));grid-template-rows:repeat(${+g.v}, var(--gc))">${cells}${placed}</div>`;
      const at = lay && lay[g.name];
      // 게임 화면 배치가 있으면 그 자리에(이름은 마우스를 올리면), 없으면 차례로 나열
      return at ? `<div class="at-gbox at-gpos" title="${tip}" style="left:calc(${at.x} * var(--gc));top:calc(${at.y} * var(--gc))">${grid}</div>`
        : `<div class="at-gbox" title="${tip}"><span class="at-muted">${label}</span>${grid}</div>`;
    }).join('');
    const sel = picked;
    const limits = lims.length ? `<ul class="at-glims" aria-label="${esc(tr(T('칸 제한', 'Grid limits')))}">${lims.map((l, i) => `<li><i class="lim${i % 4 + 1}" aria-hidden="true"></i>${esc(fmt(tr(l.n > 1 ? T('{w}만 · {n}곳', '{w} only · {n}') : T('{w}만', '{w} only')), { w: l.w, n: l.n }))}</li>`).join('')}</ul>` : '';
    const tools = sel ? `<div class="at-gtools"><b>${esc(bname(sel._tpl))}</b>${btn('grot', esc(tr(T('돌리기 (R)', 'Rotate (R)'))))}${btn('gdel', esc(tr(T('지우기', 'Remove'))))}${btn('gsel|' + sel._id, esc(tr(T('고르기 풀기', 'Deselect'))), 'link')}<span class="at-muted">${esc(tr(T('빈칸을 누르면 그리로 옮깁니다', 'Click an empty cell to move it there')))}</span></div>`
      : `<p class="at-hint">${esc(tr(T('빈칸을 누르면 거기에 넣을 물건을 고릅니다. 물건을 누르면 돌리기·옮기기·지우기.', 'Click an empty cell to put an item there. Click an item to rotate, move or remove it.')))}</p>`;
    return `<div class="at-sub-h at-gh">${esc(tr(T('안에 든 것 (봇에게 이 자리 그대로)', 'Inside (bots get these exact spots)')))}${btn('gbig', esc(tr(gBig() ? T('칸 작게 보기', 'Smaller cells') : T('칸 크게 보기', 'Bigger cells'))), 'link', ` aria-pressed="${gBig()}"`)}</div>
      ${lay ? `<div class="at-gscroll"><div class="at-grids${gBig() ? ' big' : ''} at-glay" style="width:calc(${lay._w} * var(--gc) + 2px);height:calc(${lay._h} * var(--gc) + 2px)">${boxes}</div></div><p class="at-hint">${esc(tr(T('게임 인벤토리와 같은 배치입니다.', 'Same layout as the in-game inventory.')))}</p>` : `<div class="at-grids${gBig() ? ' big' : ''}">${boxes}</div>`}${limits}${tools}${ui.undo.length ? `<div class="at-pickbar">${btn('gundo', esc(tr(T('되돌리기 (Ctrl+Z)', 'Undo (Ctrl+Z)'))), 'link')}</div>` : ''}`;
  }
  function gridAct(a, x, y, z) {
    const s = curEdit(), v = slotVal(s, ui.slot);
    if (a === 'gundo') {
      const u = ui.undo.pop(); if (!u) return; ui.undoBar = null;
      const se = edit().sets.find(t => t && t.id === u.sel);
      if (se) { se.slots = se.slots || {}; if (u.val === undefined) delete se.slots[u.slot]; else se.slots[u.slot] = u.val;
        ui.sel = se.id; if (!u.stay) ui.slot = u.slot; ui.gsel = null; if (ui.slot === 'ArmBand') ui.belt = isBeltVal(se.slots.ArmBand); return done(se.id); }
      return H.rerender();
    }
    if (!v || !Array.isArray(v.items)) return;
    const root = v.items[0], gi = ui.gridInfo[root._tpl]; if (!gi) return;
    const sel = ui.gsel && v.items.find(t => t._id === ui.gsel);
    if (a === 'gsel') { ui.gsel = ui.gsel === x ? null : x; return H.rerender(); }
    if (a === 'grot' && sel) {
      const g = gi.grids.find(t => t.name === sel.slotId), r = rotOf(sel.location) ? 0 : 1, [w, h] = dimsOf(sel._tpl, r);
      if (!g || !fits(v.items, root, g, +sel.location.x || 0, +sel.location.y || 0, w, h, sel._id)) return H.toast(tr(T('돌리면 자리가 모자랍니다', 'No room to rotate here')));
      snapshot(v); sel.location = { x: +sel.location.x || 0, y: +sel.location.y || 0, r }; return done(s.id);
    }
    if (a === 'gdel' && sel) { snapshot(v); v.items = dropTree(v.items, sel._id); ui.gsel = null; return done(s.id); }
    if (a === 'gcell') {
      const g = gi.grids.find(t => t.name === x), cx = +y, cy = +z; if (!g) return;
      if (sel) {
        const r = rotOf(sel.location), [w, h] = dimsOf(sel._tpl, r), gl0 = ui.gridItems[root._tpl + '|' + g.name];
        if (!gl0 || gl0.loading) { loadGridItems(root._tpl, g.name); return H.toast(tr(T('목록을 불러오는 중입니다', 'Loading the list…'))); }
        const no = whyNot(root._tpl, g, sel._tpl);
        if (no) return H.toast(fmt(tr(T('{i} — 넣지 못했습니다. {w}', '{i} — not placed. {w}')), { i: bname(sel._tpl), w: no }));
        const sp = nearSpot(v.items, root, g, sel._tpl, cx, cy, r, sel._id);
        if (!sp) return H.toast(tr(T('이 칸 묶음에는 들어갈 빈자리가 없습니다', 'No free space for it in this grid')));
        if (sel.slotId === g.name) fx('gi:' + sel._id, 'move', { dx: (+sel.location.x || 0) - sp.x, dy: (+sel.location.y || 0) - sp.y, w: dimsOf(sel._tpl, sp.r)[0] });
        else fx('gi:' + sel._id, 'in');
        snapshot(v); sel.slotId = g.name; sel.location = { x: sp.x, y: sp.y, r: sp.r }; return done(s.id);
      }
      const key = root._tpl + '|' + g.name, gl = ui.gridItems[key];
      if (!gl || gl.loading) { loadGridItems(root._tpl, g.name); return H.toast(tr(T('목록을 불러오는 중입니다', 'Loading the list…'))); }
      const setId = s.id, slot = ui.slot;
      const ws = WEAPON_SLOTS_FOR_COMPAT.map(wk => slotVal(s, wk)).filter(wv => modeOf(wv) === 'fixed').map(wv => wv.items[0]._tpl);
      openPicker({ title: `${bname(root._tpl)} · ${fmt(tr(T('칸 {n}', 'Grid {n}')), { n: g.name })} (${cx + 1},${cy + 1})`, list: entriesFor(gl.ids), compatFor: ws,
        only: onlyOf(g) ? onlyText(onlyOf(g)) : '', refuse: id => whyNot(root._tpl, g, id),
        onPick: id => {
          const se = edit().sets.find(t => t && t.id === setId), ve = slotVal(se, slot); if (!ve || !Array.isArray(ve.items)) return H.rerender();
          const sp = nearSpot(ve.items, ve.items[0], g, id, cx, cy, 0, null);
          if (!sp) { H.toast(tr(T('이 칸 묶음에는 들어갈 빈자리가 없습니다', 'No free space for it in this grid'))); return H.rerender(); }
          const nid = newId(); fx('gi:' + nid, 'in');
          snapshot(ve); ve.items.push({ _id: nid, _tpl: id, parentId: ve.items[0]._id, slotId: g.name, location: { x: sp.x, y: sp.y, r: sp.r } }); done(setId);
        } });
    }
  }

  /* ---------- 탄창 줄 ---------- */
  // contents.magRows[무기 칸] = [{mag, n, ammo}]. 고치면 그 무기 줄이 만든 격자 물건(mr = 무기 칸 표시)만 지우고
  // 조끼 → 벨트(완장 칸) → 주머니 → 가방의 첫 빈자리에 다시 넣는다(격자 필터는 서버 gridsfor). 탄은 탄창 용량만큼.
  const MR_HOLDERS = ['TacticalVest', 'ArmBand', 'Pockets', 'Backpack'];
  ui.mrMiss = {}; ui.mrNone = {}; ui.gridsFor = {};
  const wait = async (ok, n = 40) => { for (let i = 0; i < n && !ok(); i++) await new Promise(r => setTimeout(r, 50)); };
  async function gridsForItem(tpl, item) {
    const key = tpl + '|' + item; if (ui.gridsFor[key]) return ui.gridsFor[key];
    let r = null; try { r = await apiQuiet('gridsfor?tpl=' + encodeURIComponent(tpl) + '&item=' + encodeURIComponent(item)); } catch (_) { }
    return (ui.gridsFor[key] = r && Array.isArray(r.grids) ? r.grids : []);
  }
  // 누른 칸에서 가장 가까운 빈자리(5차 후기 — 딱 그 자리만 보니 빈 공간이 있어도 안 옮겨짐): 누른 칸을 덮는 자리 > 가까운 자리, 같은 거리면 지금 방향
  function nearSpot(items, root, g, tpl, cx, cy, r0, skip) {
    let best = null;
    for (const r of [r0, r0 ? 0 : 1]) {
      const [w, h] = dimsOf(tpl, r);
      for (let y = 0; y + h <= +g.v; y++) for (let x = 0; x + w <= +g.h; x++) {
        if (!fits(items, root, g, x, y, w, h, skip)) continue;
        const dx = cx < x ? x - cx : cx > x + w - 1 ? cx - (x + w - 1) : 0, dy = cy < y ? y - cy : cy > y + h - 1 ? cy - (y + h - 1) : 0;
        const d = (dx + dy) * 1000 + Math.abs(x - cx) + Math.abs(y - cy) + (r === r0 ? 0 : 0.5);
        if (!best || d < best.d) best = { x, y, r, d };
      }
    }
    return best;
  }
  function findSpot(items, root, g, tpl) {
    for (let y = 0; y < +g.v; y++) for (let x = 0; x < +g.h; x++) for (const r of [0, 1]) { const [w, h] = dimsOf(tpl, r); if (fits(items, root, g, x, y, w, h, null)) return { x, y, r }; }
    return null;
  }
  async function relayoutMags(setId, k) {
    const find = () => edit().sets.find(x => x && x.id === setId);
    let s = find(); if (!s) return;
    const rows = ((s.contents && s.contents.magRows) || {})[k] || [];
    // 먼저 필요한 자료를 다 받아 두고(격자·필터), 그다음 한 번에 고친다 — 기다리는 사이 바뀐 상태를 반쯤 고치지 않게
    const holders = MR_HOLDERS.filter(hk => modeOf(slotVal(s, hk)) === 'fixed').map(hk => ({ hk, tpl: slotVal(s, hk).items[0]._tpl }));
    for (const h of holders) { loadGrids(h.tpl); await wait(() => ui.gridInfo[h.tpl] && !ui.gridInfo[h.tpl].loading); }
    const allow = {};
    for (const h of holders) for (const row of rows) if (row.mag) allow[h.tpl + '|' + row.mag] = await gridsForItem(h.tpl, row.mag);
    s = find(); if (!s) return;
    for (const h of holders) { const v = slotVal(s, h.hk); if (v && Array.isArray(v.items)) v.items = v.items.filter(it => it.mr !== k); }
    let miss = 0, none = 0;
    for (const row of rows) {
      if (row.mag && holders.length && !holders.some(h => (allow[h.tpl + '|' + row.mag] || []).length)) { none += Math.max(0, +row.n || 0); continue; } // 탄창을 받는 칸이 아예 없음
      const cap = Math.max(0, Math.min(1000, +((ui.briefs[row.mag] || {}).cap) || 0));
      for (let i = 0; i < (+row.n || 0); i++) {
        let put = false;
        for (const h of holders) {
          const v = slotVal(s, h.hk), gi = ui.gridInfo[h.tpl]; if (!v || !Array.isArray(v.items) || !gi) continue;
          const root = v.items[0], ok = allow[h.tpl + '|' + row.mag] || [];
          for (const g of gi.grids) {
            if (!ok.includes(g.name)) continue;
            const at = findSpot(v.items, root, g, row.mag); if (!at) continue;
            const m = { _id: newId(), _tpl: row.mag, parentId: root._id, slotId: g.name, location: at, mr: k };
            v.items.push(m);
            if (row.ammo && cap > 0) v.items.push({ _id: newId(), _tpl: row.ammo, parentId: m._id, slotId: 'cartridges', upd: { StackObjectsCount: cap }, mr: k });
            put = true; break;
          }
          if (put) break;
        }
        if (!put) miss++;
      }
    }
    ui.mrMiss[setId + '|' + k] = miss; ui.mrNone[setId + '|' + k] = none;
    done(setId);
  }
  function magRows(s, k, o) {
    const c = s.contents || {}, rows = ((c.magRows || {})[k]) || [], miss = ui.mrMiss[s.id + '|' + k] || 0, none = ui.mrNone[s.id + '|' + k] || 0;
    const opt = (list, val, lab = bname) => (list || []).map(id => `<option value="${esc(id)}"${id === val ? " selected" : ""}>${esc(lab(id))}</option>`).join("");
    const lines = rows.map((r, i) => `<div class="at-mrow"><select data-at-in="mrmag|${k}|${i}" aria-label="${esc(tr(T('탄창', 'Magazine')))}">${opt(o && o.mags, r.mag)}</select>
      <input type="number" min="0" max="10" step="1" inputmode="numeric" value="${+r.n || 0}" data-at-in="mrn|${k}|${i}" aria-label="${esc(tr(T('개수', 'Count')))}">
      <select data-at-in="mrammo|${k}|${i}" aria-label="${esc(tr(T('탄', 'Ammo')))}">${opt(o && o.ammo, r.ammo, ammoLabel)}</select>${btn('mrdel|' + k + '|' + i, esc(tr(T('빼기', 'Remove'))), 'link')}</div>`).join('');
    return `<div class="at-mrows"><span class="at-muted">${esc(tr(beltOn() ? T('예비 탄창 (조끼 → 벨트 → 주머니 → 가방 빈자리에 넣음)', 'Spare magazines (rig → belt → pockets → backpack, first free spot)') : T('예비 탄창 (조끼 → 주머니 → 가방 빈자리에 넣음)', 'Spare magazines (rig → pockets → backpack, first free spot)')))}</span>${lines}
      ${btn('mradd|' + k, esc(tr(T('탄창 줄 추가', 'Add magazine row'))), 'link')}${miss ? `<p class="at-note">${esc(fmt(tr(T('못 넣은 탄창 {n}개 — 빈자리가 모자랍니다', '{n} magazine(s) did not fit — not enough free space')), { n: miss }))}</p>` : ''}${none ? `<p class="at-note">${esc(fmt(tr(T('못 넣은 탄창 {n}개 — 이 세트의 조끼·가방에는 탄창을 받는 칸이 없습니다', '{n} magazine(s) not placed — nothing in this set takes magazines')), { n: none }))}</p>` : ''}</div>`;
  }

  function contents(s) {
    const c = s.contents, auto = !c || typeof c !== 'object';
    let h = `<div class="at-sub-h">${esc(tr(T('탄·약·수류탄', 'Ammo, meds, grenades')))}</div><div class="at-seg" role="group"><button data-at="contents|auto" aria-pressed="${auto}">${esc(tr(T('세트에서 자동', 'From the set')))}</button><button data-at="contents|pick" aria-pressed="${!auto}">${esc(tr(T('직접 고르기', 'Choose')))}</button></div>`;
    if (auto) return h + `<p class="at-hint">${esc(tr(T('세트 안 무기의 탄·탄창, 주머니·조끼·가방 안 약·수류탄을 그대로 씁니다.', 'Uses the rounds and magazines in the set\'s guns and the meds and grenades in its pockets, rig and backpack.')))}</p>`;
    for (const k of WEAPON) {
      const v = slotVal(s, k); if (modeOf(v) !== 'fixed') continue;
      const tpl = v.items[0]._tpl, o = ui.opts[tpl]; if (!o) loadOptions(tpl);
      const sel = (kind, list, val) => `<select data-at-in="${kind}|${k}"><option value="">${esc(tr(kind === 'mag' && freeParts(v) ? T('Gravity가 고름', 'Gravity picks') : T('세트 그대로', 'As in the set')))}</option>${(list || []).map(id => `<option value="${esc(id)}"${id === val ? ' selected' : ''}>${esc(kind === "ammo" ? ammoLabel(id) : bname(id))}</option>`).join('')}</select>`;
      h += `<div class="at-wpn"><b>${esc(name(tpl))}</b><label>${esc(tr(T('탄', 'Ammo')))}${sel('ammo', o && o.ammo, v.ammo != null ? v.ammo : (c.ammo || {})[k])}</label><label>${esc(tr(T('탄창', 'Magazine')))}${sel('mag', o && o.mags, v.mag != null ? v.mag : (c.mags || {})[k])}</label>${magRows(s, k, o)}</div>`;
    }
    if (!ui.kinds) loadKinds();
    h += `<p class="at-hint">${esc(tr(T('고르지 않은 종류는 Gravity 규칙대로 넣습니다.', 'Kinds left empty follow the Gravity rules.')))}</p>`;
    const ids = l => (Array.isArray(l) ? l : []).map(x => x && x.tpl).filter(Boolean);
    // 고른 것 = 그림 칩(빼기 단추), 고르기 = 넓게 고르기 창(여러 개를 켜고 끔)
    const chips = (kind, title, chosen) => { wantBriefs(chosen);
      return `<div class="at-kind"><div class="at-kind-h"><b>${esc(fmt(tr(title), { n: chosen.length }))}</b>${btn('kindpick|' + kind, esc(tr(T('넓게 고르기', 'Browse all'))), 'link')}</div>
        <div class="at-kchips">${chosen.map(id => `<span class="at-kchip">${photo(one(id), 'sm')}<span>${esc(bname(id))}</span><button class="at-kx" data-at="kindx|${kind}|${esc(id)}" aria-label="${esc(fmt(tr(T('{n} 빼기', 'Remove {n}')), { n: bname(id) }))}">${XSVG}</button></span>`).join('')
          || `<span class="at-muted">${esc(tr(T('고른 것 없음 — Gravity 규칙대로', 'None chosen — Gravity rules')))}</span>`}</div></div>`; };
    h += chips('med', T('회복약 {n}종', 'Meds: {n}'), ids(c.meds));
    h += chips('nade', T('수류탄 {n}종', 'Grenades: {n}'), ids(c.grenades));
    return h;
  }
  const XSVG = '<svg viewBox="0 0 16 16" width="12" height="12" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/></svg>';
  function kindList(kind) { const s = cur(), c = s && s.contents, l = c && Array.isArray(c[kind === 'med' ? 'meds' : 'grenades']) ? c[kind === 'med' ? 'meds' : 'grenades'] : []; return l.map(x => x && x.tpl).filter(Boolean); }
  function toggleKind(kind, tpl) {
    const s = curEdit(); if (!s || !tpl) return;
    s.contents = s.contents || { ammo: {}, mags: {}, meds: [], grenades: [] };
    const f = kind === 'med' ? 'meds' : 'grenades', l = Array.isArray(s.contents[f]) ? s.contents[f] : (s.contents[f] = []);
    const i = l.findIndex(x => x && x.tpl === tpl);
    if (i >= 0) l.splice(i, 1); else if (l.length < 40) l.push({ tpl, w: 1 });
    done(s.id);
  }
  function pickKind(kind) {
    const all = ui.kinds ? (kind === 'med' ? ui.kinds.meds : ui.kinds.grenades) || [] : [];
    wantBriefs(all);
    openPicker({ title: tr(kind === 'med' ? T('회복약 — 여러 개 고르기', 'Meds — pick several') : T('수류탄 — 여러 개 고르기', 'Grenades — pick several')),
      multi: true, list: () => entriesFor(all), isSel: id => kindList(kind).includes(id), onPick: id => toggleKind(kind, id) });
  }

  /* ---------- 레이드 뽑기(3차 후기 10번) ---------- */
  // 이 세트를 쓰는 봇·티어 줄 하나에서 봇 10명을 굴린다: 입을 확률로 세트를 입을지, 줄 값으로 어느 세트인지. 안 입으면 Gravity 조립.
  function rollRaid(s) {
    const u = usesOf(s.id); if (!u.length) { ui.raid = { set: s.id, bots: null }; return; }
    let at = ui.raid && ui.raid.set === s.id && ui.raid.at && u.some(x => x.r + '|' + x.t === ui.raid.at) ? ui.raid.at : null;
    if (!at) { const best = u.slice().sort((a, b) => b.real - a.real)[0]; at = best.r + '|' + best.t; }
    const [r, t] = at.split('|'), p = placeOf(r, t) || {}, list = (p.sets || []).filter(e => e && e.id), share = +p.share || 0, tot = list.reduce((a, x) => a + wOf(x), 0);
    const bots = [];
    for (let i = 0; i < 10; i++) {
      if (!list.length || !(tot > 0) || Math.random() * 100 >= share) { bots.push(''); continue; }
      let roll = Math.random() * tot, j = 0;
      for (; j < list.length - 1; j++) { if (roll < wOf(list[j])) break; roll -= wOf(list[j]); }
      bots.push(list[j].id);
    }
    ui.raid = { set: s.id, at, bots };
  }
  function samplePanel() {
    const s = cur(); if (!s) return '';
    if (!ui.raid || ui.raid.set !== s.id) rollRaid(s);
    const head = `<header>${esc(fmt(tr(T('레이드 뽑기 — {n}', 'Raid roll — {n}')), { n: sName(s) }))}<span class="at-sp"></span>${ui.raid.bots ? btn('sample|again', esc(tr(T('다시 뽑기', 'Roll again'))), 'primary') : ''}${btn('panel', esc(tr(T('닫기', 'Close'))))}</header>`;
    if (!ui.raid.bots) return `<section class="at-panel at-drawer at-raid">${head}<p class="at-empty">${esc(tr(T('이 세트는 아직 어느 봇에도 배치하지 않았습니다. 장비 판의 "세트 배치"로 봇을 고르세요.', 'This set is not placed on any bot yet. Pick bots with "Place set" on the board.')))}</p>${btn('placebox', esc(tr(T('세트 배치 열기', 'Open Place set'))), 'primary')}</section>`;
    const [r, t] = ui.raid.at.split('|'), p = placeOf(r, t) || {}, u = usesOf(s.id), me = u.find(x => x.r === r && x.t === t) || { real: 0, pick: 0 };
    const ctx = u.map(x => `<button class="at-tchip" data-at="raidat|${esc(x.r)}|${esc(x.t)}" aria-pressed="${x.r + '|' + x.t === ui.raid.at}">${esc(roleLabel(x.r) + ' · ' + tierLabel(x.t))} <span class="at-num">${x.real}%</span></button>`).join('');
    const nm = id => { const z = sets().find(x => x.id === id); return z ? sName(z) : id; };
    const mine = ui.raid.bots.filter(b => b === s.id).length, grav = ui.raid.bots.filter(b => !b).length, other = 10 - mine - grav;
    const cells = ui.raid.bots.map((b, i) => `<li class="at-rb ${b === s.id ? 'me' : b ? 'other' : 'grav'}"><span class="at-num">${i + 1}</span><b>${esc(b === s.id ? tr(T('이 세트', 'This set')) : b ? nm(b) : tr(T('Gravity 조립', 'Gravity build')))}</b></li>`).join('');
    return `<section class="at-panel at-drawer at-raid">${head}
      <div class="at-pb-t"><span class="at-cap">${esc(tr(T('봇 · 티어', 'Bot · tier')))}</span><div class="at-tchips">${ctx}</div></div>
      <div class="at-raid-sum"><div><b class="at-num">${mine}</b><span>${esc(tr(T('이 세트', 'This set')))}</span></div><div><b class="at-num">${other}</b><span>${esc(tr(T('다른 세트', 'Other sets')))}</span></div><div><b class="at-num">${grav}</b><span>${esc(tr(T('Gravity 조립', 'Gravity build')))}</span></div></div>
      <ol class="at-rbots">${cells}</ol>
      <p class="at-hint">${esc(fmt(tr(T('{r} · {t} 봇 10명을 굴린 결과입니다. 입을 확률 {s}% × 이 세트를 고를 확률 {p}% = 평균 10명 중 {e}명.', 'Ten {r} · {t} bots rolled. Wear chance {s}% × chance to pick this set {p}% = {e} of 10 on average.')), { r: roleLabel(r), t: tierLabel(t), s: +p.share || 0, p: me.pick, e: (me.real / 10).toFixed(1) }))}</p></section>`;
  }

  /* ---------- 배치 복사: 지금 봇의 티어 줄(고른 것, 안 고르면 정한 줄 전부)을 고른 봇의 같은 티어로 ---------- */
  const ownTiers = r => TIER_KEYS.filter(t => placeOf(r, t));
  function copyPanel() {
    const box = (kind, k, label) => `<label><input type="checkbox" data-at-in="${kind}|${esc(k)}"${ui.cp[kind === 'cpr' ? 'r' : 't'][k] ? ' checked' : ''}>${esc(label)}</label>`;
    const own = ownTiers(ui.role);
    return `<section class="at-panel at-drawer"><header>${esc(tr(T('이 봇의 배치를 다른 봇으로 복사', 'Copy this bot\'s placement to other bots')))}<span class="at-sp"></span>${btn('panel|', esc(tr(T('닫기', 'Close'))))}</header>
      <p class="at-hint">${esc(fmt(tr(T('지금: {r} — 정한 줄 {t}. 티어를 안 고르면 정한 줄 전부를 같은 티어로 복사합니다. 고른 봇의 그 줄은 이것으로 바뀝니다.', 'Now: {r} — rows set: {t}. With no tier picked, every set row is copied to the same tier. Those rows of the picked bots are replaced.')), { r: roleLabel(ui.role), t: own.map(tierLabel).join(', ') || '—' }))}</p>
      <div class="at-sub-h">${esc(tr(T('봇', 'Bots')))}</div><div class="at-chk">${(H.roles || []).filter(r => r.id !== ui.role).map(r => box('cpr', r.id, tr(r.name))).join('')}</div>
      <div class="at-sub-h">${esc(tr(T('티어 줄', 'Tier rows')))}</div><div class="at-chk">${own.map(k => box('cpt', k, tierLabel(k))).join('')}</div>
      <div class="at-pickbar">${btn('cpgo', esc(tr(T('복사', 'Copy'))), 'primary')}</div></section>`;
  }
  function copyPlace() {
    const own = ownTiers(ui.role), picked = own.filter(k => ui.cp.t[k]), tiers = picked.length ? picked : own;
    if (!tiers.length) return H.toast(tr(T('복사할 배치가 없습니다 — 비율이나 세트를 먼저 정하세요', 'Nothing to copy — set a share or sets first')));
    const roles = Object.keys(ui.cp.r).filter(k => ui.cp.r[k] && k !== ui.role);
    if (!roles.length) return H.toast(tr(T('복사할 봇을 고르세요', 'Pick bots to copy to')));
    const to = []; for (const r of roles) for (const t of tiers) to.push([r, t]);
    const busy = to.filter(([r, t]) => { const q = placeOf(r, t); return q && (+q.share || (q.sets || []).length); }).length;
    if (busy && !askOk('cpgo', fmt(tr(T('이미 배치가 있는 {n}곳을 덮어씁니다. 계속할까요?', 'This replaces the placement in {n} place(s). Continue?')), { n: busy }))) return;
    const a = edit();
    for (const [r, t] of to) { const src = placeOf(ui.role, t); (a.place[r] || (a.place[r] = {}))[t] = JSON.parse(JSON.stringify({ share: +src.share || 0, sets: (src.sets || []).filter(e => e && e.id) })); }
    H.toast(fmt(tr(T('{n}곳에 복사했습니다', 'Copied to {n} place(s)')), { n: to.length }));
    return done();
  }

  /* ---------- 다른 모드의 세트 묶음(user/mods/<모드>/appletree/*.json): 처음엔 꺼짐, 켜면 세트·배치를 설정에 넣음 ---------- */
  const packSets = id => sets().filter(s => s.source === 'pack:' + id);
  function packsPanel(inline) {
    if (ui.packs === null && ui.busy !== 'packs') loadPacks();
    const ps = ui.packs || [];
    const row = p => {
      const on = packSets(p.id), old = on.some(s => s.packHash !== p.hash);
      const state = p.error ? `<span class="at-chip bad">${esc(p.error)}</span>`
        : !on.length ? `<span class="at-muted">${esc(tr(T('꺼짐', 'Off')))}</span>`
        : `<span class="at-chip ok">${esc(fmt(tr(T('켜짐 · 세트 {n}개', 'On · {n} set(s)')), { n: on.length }))}</span>${old ? ` <span class="at-chip warn">${esc(tr(T('새 판 있음', 'New version')))}</span>` : ''}`;
      const acts = p.error ? '' : !on.length ? btn('packon|' + p.id, esc(fmt(tr(T('켜기 (세트 {n}개)', 'Turn on ({n} sets)')), { n: (p.sets || []).length })), 'primary')
        : (old ? btn('packon|' + p.id, esc(tr(T('새 판으로 바꾸기', 'Update to new version'))), 'primary') : '') + btn('packoff|' + p.id, esc(tr(T('빼기', 'Remove'))));
      return `<li><span><b>${esc(tr(T((p.name || {}).ko || p.file, (p.name || {}).en || p.file)))}</b> <span class="at-muted">${esc(p.mod)}</span></span><span>${state}</span><span class="at-imp">${acts}</span></li>`;
    };
    return `<section class="at-panel${inline ? "" : " at-drawer"}"><header>${esc(tr(T("다른 모드가 준 세트", "Sets from other mods")))}${inline ? "" : `<span class="at-sp"></span>${btn("panel|", esc(tr(T("닫기", "Close"))))}`}</header>
      <p class="at-hint">${esc(tr(T('모드 폴더 안 appletree/*.json 파일입니다. 켜면 그 세트와 배치가 내 설정에 들어가고(있던 배치의 비율은 그대로), 빼면 같이 빠집니다. 저장해야 봇에게 적용됩니다.', 'Files in appletree/*.json inside a mod folder. Turning one on adds its sets and placement to your settings (existing shares stay); removing takes them out. Save to apply to bots.')))}</p>
      ${ui.packs === null ? `<p class="at-muted">${esc(tr(T('묶음을 찾는 중…', 'Looking for packs…')))}</p>` : !ps.length ? `<p class="at-empty">${esc(tr(T('설치된 세트 묶음이 없습니다', 'No set packs installed')))}</p>` : `<ul class="at-list">${ps.map(row).join('')}</ul>`}</section>`;
  }
  function packOn(id) {
    const p = (ui.packs || []).find(x => x.id === id); if (!p || p.error) return;
    const a = edit(), have = new Map(a.sets.map((s, i) => [s.id, i]));
    const fresh = (p.sets || []).filter(s => s && s.id && !have.has(s.id)).length;
    if (a.sets.length + fresh > 200) return H.toast(tr(T('세트는 200개까지', 'Up to 200 sets')));
    for (const s of p.sets || []) { if (!s || !s.id) continue; const c = JSON.parse(JSON.stringify(s)); if (have.has(s.id)) a.sets[have.get(s.id)] = c; else a.sets.push(c); }
    for (const [role, byTier] of Object.entries(p.place || {})) for (const [t, q] of Object.entries(byTier || {})) {
      const r = a.place[role] || (a.place[role] = {});
      if (!r[t]) { r[t] = JSON.parse(JSON.stringify(q)); continue; }
      const dst = r[t]; dst.sets = Array.isArray(dst.sets) ? dst.sets : [];
      for (const e of q.sets || []) if (!dst.sets.some(x => x.id === e.id)) dst.sets.push({ id: e.id, w: e.w });
    }
    H.toast(fmt(tr(T('묶음 세트 {n}개를 넣었습니다 — 저장하면 적용됩니다', 'Added {n} pack set(s) — save to apply')), { n: (p.sets || []).length }));
    return done();
  }
  function packOff(id) {
    const ids = new Set(packSets(id).map(s => s.id)); if (!ids.size) return;
    if (!askOk('packoff|' + id, fmt(tr(T('묶음 세트 {n}개를 빼고 배치에서도 지울까요?', 'Remove {n} pack set(s) and their placement?')), { n: ids.size }))) return;
    const a = edit(); a.sets = a.sets.filter(s => !ids.has(s.id));
    for (const r of Object.values(a.place)) for (const t of Object.values(r || {})) if (t && Array.isArray(t.sets)) t.sets = t.sets.filter(e => !ids.has(e.id));
    if (ids.has(ui.sel)) ui.sel = null;
    return done();
  }

  function panel() {
    if (ui.panel === 'sample') return samplePanel();
    if (ui.panel === 'import') {
      if (!ui.profiles && ui.busy !== 'profiles') loadProfiles();
      const ps = ui.profiles || [], p = ps.find(x => x.id === ui.profile);
      const row = (b, kind) => `<li><span>${esc(b.name)}</span>${kind === 'weapon' ? `<span class="at-imp">${btn('imp|' + b.id + '|FirstPrimaryWeapon', esc(tr(T('주무기 1', 'Primary 1'))))}${btn('imp|' + b.id + '|SecondPrimaryWeapon', esc(tr(T('주무기 2', 'Primary 2'))))}${btn('imp|' + b.id + '|Holster', esc(tr(T('권총', 'Pistol'))))}</span>` : btn('imp|' + b.id, esc(tr(T('가져오기', 'Import'))))}</li>`;
      return `<section class="at-panel at-drawer"><header>${esc(tr(T('게임에서 가져오기', 'Import from game')))}<span class="at-sp"></span>${btn('panel|', esc(tr(T('닫기', 'Close'))))}</header>
        ${ui.profiles === null ? `<p class="at-muted">${esc(tr(T('프로필을 읽는 중…', 'Reading profiles…')))}</p>` : !ps.length ? `<p class="at-empty">${esc(tr(T('프로필이 없습니다', 'No profiles')))}</p>` : `
        <label class="at-field">${esc(tr(T('프로필', 'Profile')))}<select data-at-in="profile">${ps.map(x => `<option value="${esc(x.id)}"${x.id === ui.profile ? ' selected' : ''}>${esc(x.name)}</option>`).join('')}</select></label>
        <div class="at-cols"><div><div class="at-sub-h">${esc(tr(T('장비 세트', 'Equipment builds')))}</div><ul class="at-list">${(p && p.equipment || []).map(b => row(b, 'eq')).join('') || `<li class="at-muted">${esc(tr(T('저장한 장비 세트가 없습니다', 'No saved equipment builds')))}</li>`}</ul></div>
        <div><div class="at-sub-h">${esc(tr(T('무기 빌드', 'Weapon builds')))}</div><ul class="at-list">${(p && p.weapons || []).map(b => row(b, 'weapon')).join('') || `<li class="at-muted">${esc(tr(T('저장한 무기 빌드가 없습니다', 'No saved weapon builds')))}</li>`}</ul></div></div>
        ${cur() ? btn('myclothes', esc(tr(T('이 프로필 캐릭터 옷을 고른 세트에', 'Use this profile\'s clothing on the selected set')))) : ''}`}
      </section>`;
    }
    if (ui.panel === 'copy') return copyPanel();
    if (ui.panel === 'packs') return packsPanel();
    if (ui.panel === 'share') {
      return `<section class="at-panel at-drawer"><header>${esc(tr(T('나눔 코드', 'Share code')))}<span class="at-sp"></span>${btn('panel|', esc(tr(T('닫기', 'Close'))))}</header>
        <div class="at-cols"><div><div class="at-sub-h">${esc(tr(T('보내기', 'Send')))}</div>${btn('encode|one', esc(tr(T('고른 세트 코드 만들기', 'Code for the selected set'))))} ${cur() && cur().group ? btn('encode|group', esc(fmt(tr(T('그룹 "{g}" 전부', 'Whole group "{g}"')), { g: cur().group }))) + ' ' : ''}${btn('encode|all', esc(tr(T('모든 세트', 'All sets'))))}
          ${ui.code ? `<textarea readonly rows="4" class="at-code">${esc(ui.code)}</textarea>${btn('copy', esc(tr(T('복사', 'Copy'))))}` : ''}</div>
        <div><div class="at-sub-h">${esc(tr(T('받기', 'Receive')))}</div><textarea rows="4" class="at-code" placeholder="APT1:…" data-at-in="paste">${esc(ui.paste)}</textarea>${btn('decode', esc(tr(T('세트 추가', 'Add sets'))))}</div></div>
      </section>`;
    }
    return '';
  }

  // 확인 띠: 앱 안 브라우저는 confirm()이 늘 "취소"라(12-14) 페이지 안에서 묻는다.
  // askOk(key, 글): 이번이 "계속"을 누른 뒤 다시 부른 것이면 true, 아니면 띠를 띄우고 false. key = 다시 부를 동작(data-at 값)
  // 5차 후기: 위쪽 띠로 화면이 옮겨 가 번거로움 → 마지막으로 누른 자리 옆에 작은 확인 창(화면은 그대로), Esc = 취소.
  let lastPt = null;
  try {
    document.addEventListener('pointerdown', e => { lastPt = { x: e.clientX, y: e.clientY }; }, true);
    document.addEventListener('keydown', e => { if (e.key === 'Escape' && ui.ask) { ui.ask = null; H.rerender(); } }, true);
  } catch (_) { }
  function askOk(key, msg, labels) {
    if (ui.askOk === key) { ui.askOk = null; return true; }
    ui.ask = { key, msg: String(msg || ''), at: lastPt, labels: labels || null }; H.rerender();
    try { setTimeout(() => { const b = document.querySelector('[data-at="askyes"]'); if (b) b.focus({ preventScroll: true }); }, 0); } catch (_) { }
    return false;
  }
  function askBar() {
    const q = ui.ask; if (!q) return '';
    const lines = q.msg.split('\n').filter(Boolean), L = q.labels || {};
    let pos = '';
    try {
      if (q.at && typeof innerWidth === 'number') {
        const W = 380, x = Math.max(8, Math.min(innerWidth - W - 8, q.at.x + 16));
        pos = q.at.y > innerHeight * 0.55 ? ` style="left:${x}px;bottom:${Math.max(8, Math.round(innerHeight - q.at.y + 12))}px"` : ` style="left:${x}px;top:${Math.max(8, Math.round(q.at.y + 12))}px"`;
      }
    } catch (_) { }
    return `<div class="at-ask at-askpop${pos ? '' : ' mid'}"${pos} role="alertdialog" aria-labelledby="at-ask-q"><p id="at-ask-q">${esc(lines[0] || '')}</p>${lines.length > 1 ? `<ul>${lines.slice(1).map(l => `<li>${esc(l)}</li>`).join('')}</ul>` : ''}<div class="at-ask-btns">${btn('askyes', esc(tr(L.yes || T('계속', 'Continue'))), 'primary')}${btn('askno', esc(tr(L.no || T('취소', 'Cancel'))))}</div></div>`;
  }
  function focusNewGrp() { try { setTimeout(() => { const el = document.querySelector('[data-at-in="ngname"]'); if (el) el.focus(); }, 0); } catch (_) { } }
  function makeGroup() {
    const ng = ui.newGrp; if (!ng) return;
    if (ng.ren) return renameGroup(ng.ren, ng.name);
    const g = String(ng.name || '').trim().slice(0, 24);
    if (!g) return H.toast(tr(T('그룹 이름을 적으세요', 'Type a group name')));
    if (groupsOf().includes(g)) return H.toast(tr(T('같은 이름의 그룹이 있습니다', 'A group with that name exists')));
    addGroup(g);
    if (ng.for) { const s = edit().sets.find(x => x && x.id === ng.for); if (s) s.group = g; }
    ui.newGrp = null; if (ui.fold) delete ui.fold[g];
    return done(ng.for || undefined);
  }
  function newGrpForm() {
    const ng = ui.newGrp; if (!ng) return '';
    const s = ng.for ? sets().find(x => x.id === ng.for) : null;
    if (ng.ren) return `<div class="at-newgrp"><label class="at-sub-h" for="at-ngname">${esc(fmt(tr(T('그룹 "{n}" 이름 바꾸기', 'Rename group "{n}"')), { n: ng.ren }))}</label>
      <div class="at-newgrp-row"><input id="at-ngname" type="text" maxlength="24" value="${esc(ng.name)}" data-at-in="ngname">${btn('ngok', esc(tr(T('바꾸기', 'Rename'))), 'primary')}${btn('ngcancel', esc(tr(T('취소', 'Cancel'))), 'link')}</div></div>`;
    return `<div class="at-newgrp"><label class="at-sub-h" for="at-ngname">${esc(s ? fmt(tr(T('새 그룹 — 만들면 "{n}"이(가) 들어갑니다', 'New group — "{n}" goes into it')), { n: sName(s) }) : tr(T('새 그룹', 'New group')))}</label>
      <div class="at-newgrp-row"><input id="at-ngname" type="text" maxlength="24" value="${esc(ng.name)}" placeholder="${esc(tr(T('그룹 이름 (24자까지)', 'Group name (up to 24)')))}" data-at-in="ngname">${btn('ngok', esc(tr(T('만들기', 'Create'))), 'primary')}${btn('ngcancel', esc(tr(T('취소', 'Cancel'))), 'link')}</div></div>`;
  }
  /* ---------- 우클릭 메뉴(3차 후기 18·19·23번) ---------- */
  function menuHtml() {
    const m = ui.menu; if (!m) return '';
    const it = (act, label, cls = '', extra = '') => `<button role="menuitem" class="at-mi ${cls}" data-at="${esc(act)}"${extra}>${esc(label)}</button>`;
    const sep = '<hr class="at-msep">';
    let body = '';
    if (m.kind === 'set') {
      const s = sets().find(x => x.id === m.id); if (!s) return '';
      const id = esc(s.id), gs = groupsOf();
      const sub = m.sub === 'grp' ? `<div class="at-msub">${[''].concat(gs).map(g => it('mgrp|' + s.id + '|' + (g || '-'), g || tr(T('그룹 없음', 'No group')), (s.group || '') === g ? 'on' : '')).join('')}${it('mgrp|' + s.id + '|::new', tr(T('새 그룹…', 'New group…')))}</div>` : '';
      const al = ['left', 'center', 'right'].map(a => `<button role="menuitemradio" class="at-mal" data-at="malign|${a}" aria-checked="${ui.align === a}" title="${esc(tr(a === 'left' ? T('왼쪽 정렬', 'Align left') : a === 'center' ? T('가운데 정렬', 'Align center') : T('오른쪽 정렬', 'Align right')))}">${esc(tr(a === 'left' ? T('왼쪽', 'Left') : a === 'center' ? T('가운데', 'Center') : T('오른쪽', 'Right')))}</button>`).join('');
      body = `<div class="at-mh">${esc(sName(s))}</div>${it('mren|' + s.id, tr(T('이름 바꾸기', 'Rename')))}${it('mdup|' + s.id, tr(T('복제', 'Duplicate')))}${it('msub|grp', tr(T('그룹으로 옮기기 ›', 'Move to group ›')), m.sub === 'grp' ? 'on' : '', ` aria-expanded="${m.sub === 'grp'}"`)}${sub}
        ${sep}${it('mplace|' + s.id, tr(T('세트 배치', 'Place set')))}${it('mraid|' + s.id, tr(T('레이드 뽑기', 'Raid roll')))}${it('mcode|' + s.id, tr(T('나눔 코드 만들기', 'Make a share code')))}
        ${sep}${it('mmove|' + s.id + '|-1', tr(T('위로', 'Move up')))}${it('mmove|' + s.id + '|1', tr(T('아래로', 'Move down')))}
        ${sep}<div class="at-mh">${esc(tr(T('카드 정렬', 'Card alignment')))}</div><div class="at-malign" role="group">${al}</div>
        ${sep}${it('mdel|' + s.id, tr(T('지우기', 'Delete')), 'danger')}`;
      void id;
    } else {
      const g = m.id === '-' ? '' : m.id, open = !(ui.fold || {})[m.id];
      body = `<div class="at-mh">${esc(g || tr(T('그룹 없음', 'No group')))}</div>${g ? it('gren|' + g, tr(T('이름 바꾸기', 'Rename'))) : ''}${it('gnew|' + m.id, tr(T('이 그룹에 새 세트', 'New set in this group')))}${g ? it('gcode|' + g, tr(T('그룹 나눔 코드', 'Group share code'))) : ''}
        ${it('fold|' + m.id, open ? tr(T('접기', 'Collapse')) : tr(T('펼치기', 'Expand')))}${g ? it('gmove|' + g + '|-1', tr(T('위로', 'Move up'))) + it('gmove|' + g + '|1', tr(T('아래로', 'Move down'))) : ''}
        ${g ? sep + it('grpdel|' + g, tr(T('그룹 지우기(세트는 남음)', 'Delete group (sets stay)')), 'danger') : ''}`;
    }
    const W = typeof window !== 'undefined' && window.innerWidth ? window.innerWidth : 1400, Hh = typeof window !== 'undefined' && window.innerHeight ? window.innerHeight : 900;
    const x = Math.max(8, Math.min(m.x, W - 236)), y = Math.max(8, Math.min(m.y, Hh - 420));
    return `<div class="at-menu" role="menu" aria-label="${esc(tr(T('메뉴', 'Menu')))}" style="left:${x}px;top:${y}px">${body}</div>`;
  }
  function openMenu(kind, id, x, y) {
    ui.menu = { kind, id, x, y, sub: '' }; H.rerender();
    try { setTimeout(() => { const b = document.querySelector('.at-menu [role=menuitem]'); if (b) b.focus(); }, 0); } catch (_) { }
  }
  function focusName() { try { setTimeout(() => { const el = document.querySelector('.at-name'); if (el) { el.focus(); if (el.select) el.select(); } }, 0); } catch (_) { } }
  // 세트 옮기기: before = 이 세트 앞에(그 세트의 그룹으로), after면 뒤에. before가 없으면 그룹 g의 끝으로.
  function moveSet(id, target, after, g) {
    const x = edit(), i = x.sets.findIndex(z => z && z.id === id); if (i < 0 || id === target) return;
    const [s] = x.sets.splice(i, 1);
    if (target) {
      const tg = x.sets.find(z => z && z.id === target); if (!tg) { x.sets.splice(i, 0, s); return; }
      if (tg.group) s.group = tg.group; else delete s.group;
      const j = x.sets.indexOf(tg); x.sets.splice(after ? j + 1 : j, 0, s);
    } else {
      if (g) { s.group = g; addGroup(g); } else delete s.group;
      let j = -1; x.sets.forEach((z, k) => { if (z && (z.group || '') === (g || '')) j = k; });
      x.sets.splice(j < 0 ? x.sets.length : j + 1, 0, s);
    }
    done(s.id);
  }
  // 같은 그룹 안에서 한 칸 위·아래로(키보드·메뉴용)
  function stepSet(id, d) {
    const l = sets(), s = l.find(z => z && z.id === id); if (!s) return;
    const same = l.filter(z => z && (z.group || '') === (s.group || '')), k = same.indexOf(s), o = same[k + d]; if (!o) return;
    moveSet(id, o.id, d > 0, s.group || '');
  }
  function renameGroup(from, to) {
    to = String(to || '').trim().slice(0, 24);
    if (!to) return H.toast(tr(T('그룹 이름을 적으세요', 'Type a group name')));
    if (to !== from && groupsOf().includes(to)) return H.toast(tr(T('같은 이름의 그룹이 있습니다', 'A group with that name exists')));
    const x = edit(); x.groups = (Array.isArray(x.groups) ? x.groups : []).map(g => g === from ? to : g);
    if (!x.groups.includes(to)) x.groups.push(to);
    for (const s of x.sets) if (s && s.group === from) s.group = to;
    if (ui.sf.group === from) ui.sf.group = to;
    if (ui.fold && ui.fold[from] != null) { ui.fold[to] = ui.fold[from]; delete ui.fold[from]; lsSet('appletree.fold', ui.fold); }
    ui.newGrp = null; return done();
  }
  function stepGroup(g, d) {
    const x = edit(), l = groupsOf(); x.groups = l.slice(); const i = x.groups.indexOf(g), j = i + d;
    if (i < 0 || j < 0 || j >= x.groups.length) return;
    [x.groups[i], x.groups[j]] = [x.groups[j], x.groups[i]]; done();
  }

  /* ---------- 안내(튜토리얼, 3차 후기): Gravity 안내와 같은 모양(#gTour), 첫 방문 한 번 + ? 버튼 ---------- */
  const TOUR_KEY = 'appletree.tour', TOUR_VER = '3';
  const TSTEPS = () => [
    ['sets', '.at-topbox', T('전체 스위치', 'Main switches'), T('AppleTree 세트를 쓸지, 게임에서 같이 못 입는 장비를 허용할지 정합니다. 끄면 모든 봇이 Gravity 봇별 장비대로 조립됩니다.', 'Turn AppleTree sets on or off, and choose whether gear that clashes is allowed. Off: every bot follows the Gravity per-bot gear tables.')],
    ['sets', '.at-tabrow', T('탭 다섯 개', 'Five tabs'), T('세트를 만들고(세트), 봇에 나눠 주고(배치), 봇이 무엇을 입고 나올지 미리 보고(봇 미리보기), 어디에 얼마나 쓰이는지 보고(통계), 사진·다른 모드 세트를 정합니다(설정).', 'Make sets (Sets), hand them to bots (Placement), see what bots will wear (Bot preview), see where they are used (Stats), and set pictures and other mods\' sets (Options).')],
    ['sets', '.at-sets', T('세트 목록', 'Set list'), T('세트를 끌어서 순서와 그룹을 바꾸고, 우클릭하면 이름 바꾸기·복제·배치·정렬 메뉴가 열립니다. 위 칸으로 이름·진영·티어·그룹을 거릅니다.', 'Drag sets to reorder them or move them between groups; right-click opens rename, duplicate, place and alignment. Filter by name, side, tier and group above.')],
    ['sets', '.at-slots', T('장비 칸', 'Gear slots'), T('칸을 누르면 오른쪽에서 고정·비움·Gravity를 고르고 아이템을 넣습니다. Gravity로 둔 칸은 봇별 장비 표대로 조립됩니다.', 'Click a slot, then choose Fixed, Empty or Gravity on the right and pick an item. Gravity slots follow the per-bot gear tables.')],
    ['sets', '.at-placebtn', T('세트 배치', 'Place set'), T('이 버튼으로 이 세트를 쓸 봇과 티어를 체크합니다. 레이드 뽑기는 그 봇 10명이 실제로 무엇을 입는지 굴려 봅니다.', 'Check which bots and tiers wear this set here. Raid roll rolls ten of those bots to show what they would wear.')],
    ['sets', '.at-sumbox', T('장비 요약', 'Gear summary'), T('무게·가치·인체공학·반동과 과적 막대, 방탄 등급, 무기 수치를 봅니다. 머리를 눌러 접고 펼칩니다.', 'Weight, value, ergonomics, recoil, the overweight bar, armor class and weapon numbers. Click the header to collapse it.')],
    ['place', '.at-placework', T('배치 탭', 'Placement'), T('봇을 고르고 티어 줄마다 세트를 입을 확률과 세트 값(0~100)을 정합니다. "실제 %"가 봇이 그 세트를 고를 확률입니다.', 'Pick a bot, then set the wear chance and set values (0–100) per tier row. "real %" is the chance a bot picks that set.')],
    ['roll', '.pv-pick', T('봇 미리보기', 'Bot preview'), T('봇과 티어를 고르고 뽑으면 실제 레이드와 같은 방법으로 10명을 만들어 장비·탄약·옷을 보여 줍니다. 마음에 드는 봇은 "세트로 복사"로 가져옵니다.', 'Pick a bot and tiers, then roll: ten bots are made the same way a raid makes them, with gear, ammo and clothing. Use "Copy to set" to keep one you like.')],
    ['stats', '.at-sv', T('통계', 'Stats'), T('세트별로 어느 티어에 주로 쓰이는지, 봇별로 어떤 세트를 몇 %로 입는지 봅니다.', 'See which tiers each set mostly lands on, and which sets each bot wears at what %.')],
    ['opts', '.at-tabbody .at-panel', T('설정', 'Options'), T('게임이 그린 장비 사진을 켜고 끄며, 다른 모드가 넣은 세트 묶음을 켭니다. 게임 안 창을 여는 법과 단축키도 여기 있습니다. 이 안내는 ? 버튼으로 다시 봅니다.', 'Turn game-drawn gear pictures on or off, and enable set packs from other mods. How to open the in-game window and set its key is here too. Reopen this guide with the ? button.')],
  ];
  let tour = null;
  const canTour = () => typeof document !== 'undefined' && typeof document.createElement === 'function' && typeof requestAnimationFrame === 'function';
  function openTour() {
    if (!canTour() || tour) return;
    const box = document.createElement('div'); box.id = 'gTour'; box.className = 'at-tour';
    box.innerHTML = '<div class="hole"></div><div class="card" role="dialog" aria-modal="false" aria-labelledby="atTourH" aria-live="polite"></div>';
    document.body.append(box);
    tour = { box, i: 0, tab: ui.tab };
    box.addEventListener('click', e => { const b = e.target && e.target.closest && e.target.closest('[data-tg]'); if (!b) return; e.stopPropagation(); if (b.dataset.tg === 'x') return closeTour(); const n = tour.i + +b.dataset.tg; if (n >= TSTEPS().length) return closeTour(); tour.i = Math.max(0, n); drawTour(); });
    requestAnimationFrame(drawTour);
  }
  function closeTour() {
    if (!tour) return; const t = tour; tour = null; try { t.box.remove(); } catch (_) { }
    lsSet(TOUR_KEY, TOUR_VER);
    if (ui.tab !== t.tab) { ui.tab = t.tab; H.rerender(); }
  }
  function drawTour(tries = 0) {
    if (!tour) return; const all = TSTEPS(), st = all[tour.i]; if (!st) return closeTour();
    if (ui.tab !== st[0]) { ui.tab = st[0]; ui.pk = null; H.rerender(); return requestAnimationFrame(() => drawTour(tries)); }
    const el = document.querySelector(st[1]);
    if (!el || !el.getBoundingClientRect) { if (tries < 1) return requestAnimationFrame(() => drawTour(tries + 1)); tour.i++; return tour.i < all.length ? drawTour() : closeTour(); }
    if (el.scrollIntoView) el.scrollIntoView({ block: 'center' });
    const card = tour.box.querySelector('.card'), last = tour.i === all.length - 1;
    card.innerHTML = `<h3 id="atTourH">${esc(tr(st[2]))}</h3><p>${esc(tr(st[3]))}</p><div class="foot"><span class="dots" aria-label="${tour.i + 1} / ${all.length}">${all.map((_, k) => `<i class="${k === tour.i ? 'on' : ''}"></i>`).join('')}</span><button type="button" class="skip" data-tg="x">${esc(tr(T('건너뛰기', 'Skip')))}</button>${tour.i ? `<button type="button" class="at-btn" data-tg="-1">${esc(tr(T('이전', 'Back')))}</button>` : ''}<button type="button" class="at-btn primary" data-tg="1">${esc(last ? tr(T('끝', 'Done')) : tr(T('다음', 'Next')))}</button></div>`;
    placeTour();
    const go = card.querySelector('[data-tg="1"]'); if (go && go.focus) go.focus();
  }
  function placeTour() {
    if (!tour) return; const st = TSTEPS()[tour.i], el = st && document.querySelector(st[1]); if (!el || !el.getBoundingClientRect) return;
    const r = el.getBoundingClientRect(), hole = tour.box.querySelector('.hole'), card = tour.box.querySelector('.card');
    Object.assign(hole.style, { left: r.left - 6 + 'px', top: r.top - 6 + 'px', width: r.width + 12 + 'px', height: r.height + 12 + 'px' });
    const W = window.innerWidth || 1200, Hh = window.innerHeight || 800, below = r.bottom + 16 + 200 < Hh;
    card.style.top = (below ? r.bottom + 16 : Math.max(12, r.top - 16 - card.offsetHeight)) + 'px';
    card.style.left = Math.min(Math.max(12, r.left), W - Math.min(346, W - 12)) + 'px';
  }
  if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
    window.addEventListener('scroll', () => { if (tour) requestAnimationFrame(placeTour); }, { passive: true, capture: true });
    window.addEventListener('resize', () => { if (tour) drawTour(); });
  }

  function addGroup(g) { const x = edit(); x.groups = Array.isArray(x.groups) ? x.groups : []; if (!x.groups.includes(g) && x.groups.length < 50) x.groups.push(g); }

  /* ---------- 통계(3차 후기 25·26번) ---------- */
  // 세트별: 그룹마다 묶고, 세트 줄 = 이름·진영 | 티어 분포 칸(모든 티어 + T1~T7, 진할수록 많이) | 쓰는 봇(실제 %)
  // 봇별: 봇마다 표 — 티어 | 입을 확률 막대 | 세트 이름 바로 옆 실제 %
  function statsTab() {
    const pl = peek().place || {}, ss = sets();
    const pct = n => `<b class="at-num">${n}%</b>`;
    if (ui.sv === 'bot') {
      const groups = roleGroups().map(g => {
        const rows = g.ids.filter(r => pl[r] && TIER_KEYS.some(t => pl[r][t])).map(r => {
          const tiers = TIER_KEYS.filter(t => pl[r][t]).map(t => {
            const p = pl[r][t], list = (p.sets || []).filter(e => e && e.id), share = Math.max(0, Math.min(100, +p.share || 0));
            const items = list.map((e, i) => { const s = ss.find(x => x.id === e.id); return `<span class="at-sc${s ? '' : ' gone'}"><span>${esc(s ? sName(s) : e.id)}</span>${pct(Math.round(share * realPct(list, i) / 100))}</span>`; }).join('');
            return `<tr><th scope="row">${esc(tierLabel(t))}</th><td><span class="at-bar" aria-hidden="true"><i style="transform:scaleX(${(share / 100).toFixed(2)})"></i></span><span class="at-num">${esc(fmt(tr(T('입을 확률 {s}%', 'wear chance {s}%')), { s: share }))}</span></td><td>${items || `<span class="at-muted">${esc(tr(T('세트 없음', 'No sets')))}</span>`}</td></tr>`;
          }).join('');
          const follow = TIER_KEYS.slice(1).filter(t => !pl[r][t]).length;
          return `<div class="at-bt-r"><div class="at-bt-h"><b>${esc(roleLabel(r))}</b>${pl[r].any && follow ? `<span class="at-muted">${esc(fmt(tr(T('따로 안 정한 티어 {n}개는 모든 티어를 따름', '{n} tier(s) follow All tiers')), { n: follow }))}</span>` : ''}</div>
            <table class="at-bt"><thead><tr><th scope="col">${esc(tr(T('티어', 'Tier')))}</th><th scope="col">${esc(tr(T('입을 확률', 'Wear chance')))}</th><th scope="col">${esc(tr(T('세트 · 실제 %', 'Sets · real %')))}</th></tr></thead><tbody>${tiers}</tbody></table></div>`;
        }).join('');
        return rows ? `<section class="at-panel"><header>${esc(tr(g.name))}</header>${rows}</section>` : '';
      }).join('');
      return groups || `<p class="at-empty">${esc(tr(T('아직 배치한 봇이 없습니다', 'No bot has a placement yet')))}</p>`;
    }
    if (!ss.length) return `<p class="at-empty">${esc(tr(T('아직 세트가 없습니다', 'No sets yet')))}</p>`;
    const row = s => {
      const d = tierDist(s.id), u = d.u, mx = Math.max(1, ...Object.values(d.w));
      const cells = TIER_KEYS.map(t => { const v = d.w[t] || 0; return `<span class="at-td${v ? ' on' : ''}${d.top === t ? ' top' : ''}" style="--a:${v ? (0.25 + 0.75 * v / mx).toFixed(2) : 0}" title="${esc(tierLabel(t))}">${esc(t === 'any' ? tr(T('전체', 'All')) : tierLabel(t))}</span>`; }).join('');
      // 7차 후기 7: 봇 묶음(PMC·보스 …) → 봇(USEC·BEAR …) → 티어 차례로, 묶음 사이 구분선
      const whereBy = () => { const gs = roleGroups(), seen = new Set(), out = [];
        const roleBox = r => { const l = u.filter(x => x.r === r).sort((a, b) => TIER_KEYS.indexOf(a.t) - TIER_KEYS.indexOf(b.t)); seen.add(r);
          return `<div class="at-st-r" data-r="${esc(r)}"><b>${esc(roleLabel(r))}</b><ul>${l.map(x => `<li><span>${esc(tierLabel(x.t))}</span>${pct(x.real)}</li>`).join('')}</ul></div>`; };
        for (const g of gs.concat([{ name: T('기타', 'Other'), ids: [...new Set(u.map(x => x.r))] }])) {
          const rs = g.ids.filter(r => !seen.has(r) && u.some(x => x.r === r)); if (!rs.length) continue;
          out.push(`<div class="at-st-g"><span class="at-st-gh">${esc(tr(g.name))}</span><div class="at-st-rs">${rs.map(roleBox).join('')}</div></div>`);
        }
        return `<div class="at-st-w">${out.join('')}</div>`; };
      const where = u.length ? whereBy() : `<span class="at-muted">${esc(tr(T('아직 안 씀', 'Not used yet')))}</span>`;
      const side = tr((SIDES.find(x => x[0] === s.side) || SIDES[0])[1]);
      return `<li class="at-st-s"><div class="at-st-n"><b>${esc(sName(s))}</b><span class="at-muted">${esc(side)}${u.length ? ' · ' + esc(fmt(tr(T('봇 {n}곳', '{n} place(s)')), { n: u.length })) : ''}</span>${d.top ? `<em class="at-st-top">${esc(topText(d))}</em>` : ''}</div>
        <div class="at-tdist" aria-label="${esc(tr(T('티어 분포', 'Tier spread')))}">${cells}</div>${where}</li>`;
    };
    return groupsOf().concat([NOGRP]).map(g => { const l = setsIn(g); if (!l.length) return '';
      return `<section class="at-panel"><header>${esc(g || tr(T('그룹 없음', 'No group')))}<span class="at-muted">${l.length}</span></header><ul class="at-st">${l.map(row).join('')}</ul></section>`; }).join('');
  }

  /* ---------- 설정: 사진 · 다른 모드 세트 · 도움말 ---------- */
  // 세트에 쓸 수 있는 장비(카탈로그 중 장비 칸이 있는 것) + 옷을 한 번에 그려 달라고 요청. 중복 요청 없음.
  async function preloadAll() {
    if (ui.preloading) return; if (!ui.cat) return H.toast(tr(T('목록을 읽는 중입니다 — 잠시 뒤 다시 누르세요', 'Still loading the list — try again shortly')));
    ui.preloading = true; H.rerender();
    try {
      // 카탈로그 전부: 칸 장비는 완성형(게임 프리셋)과 낱개 둘 다 — 카드는 완성형, 방탄판·부착물·조끼 안 물건 사진은 낱개를 씀
      loadPockets(); for (let n = 0; n < 60 && !ui.pockets; n++) await new Promise(r => setTimeout(r, 50));
      const ids = [...new Set(ui.cat.map(x => x.id).concat((ui.pockets || []).map(p => p.id)))];
      const eq = ui.cat.filter(x => (x.equipmentSlots || []).length).map(x => x.id);
      for (let i = 0; i < eq.length; i += 300) await fetchPresets(eq.slice(i, i + 300));
      const seen = new Set(), trees = [];
      const add = it => { const k = iconKey(it); if (k && !seen.has(k)) { seen.add(k); trees.push({ k, items: it }); } };
      for (const id of ids) { const t = treeOf(id); if (t) add(t); add(one(id)); }
      loadClothing(); for (const c of ui.clothing || []) if (/^[0-9a-f]{24}$/.test(String(c.id))) trees.push({ k: 'cloth:' + c.id, cloth: c.id });
      // 미리 만들기 목록(서버가 config/icon-prebuild.json에 기억 — 자동 미리 만들기·형식 바꾸기·다시 만들기가 이 목록을 씀).
      // 200개씩 보내고 첫 묶음만 목록을 새로 시작. 이미 있는 사진은 서버가 건너뜀.
      let queued = 0;
      for (let i = 0; i < trees.length; i += 200) {
        const r = await apiQuiet('icons/prebuild', { trees: trees.slice(i, i + 200).map(t => t.cloth ? { cloth: t.cloth } : { items: t.items }), reset: i === 0 });
        if (!r || r.error) break;
        queued += +r.queued || 0;
      }
      H.toast(fmt(tr(T('사진 {n}장을 그리도록 넣었습니다. 게임을 메인 메뉴에 두면 그립니다', 'Queued {n} pictures. The game draws them while it sits at the main menu')), { n: queued.toLocaleString('en-US') }));
      if (queued) openProg();
      await refreshPhoto();
    } finally { ui.preloading = false; if (isOpen()) H.rerender(); }
  }
  // ---------- 사진 만들기 진행 팝업: 미리 그리기·다시 만들기·형식 바꾸기 때 열림, 닫아도 계속(설정 칸 진행 줄로 다시 열기) ----------
  // 열린 동안 1초마다 진행을 읽고, 최근 20장 속도로 남은 시간을 셈. 다 끝나면 3초 뒤 저절로 닫힘.
  function openProg() { ui.prog = { at: [] }; clearTimeout(timers.prog); timers.prog = 0; pollProg(); }
  function closeProg() { ui.prog = null; clearTimeout(timers.prog); timers.prog = 0; clearTimeout(timers.progEnd); timers.progEnd = 0; }
  async function pollProg() {
    if (!ui.prog) return;
    const r = await refreshPhoto();
    const pr = ui.prog; if (!pr) return;
    const g = ui.photo.prebuild;
    if (r && !r.error && g) {
      const d = g.done + g.failed, last = pr.at[pr.at.length - 1];
      if (!last || last.d !== d) { pr.at.push({ t: Date.now(), d }); if (pr.at.length > 21) pr.at.shift(); }
      if (g.state === 'idle') { if (!timers.progEnd) timers.progEnd = setTimeout(() => { timers.progEnd = 0; closeProg(); if (isOpen()) H.rerender(); }, 3000); if (isOpen()) H.rerender(); return; }
    }
    schedProg();
  }
  // 1초 뒤 다시 읽기 — AppleTree 화면이 아니거나 창이 가려져 있으면 묻지 않고 1초 뒤 다시 본다
  function schedProg() {
    timers.prog = setTimeout(() => { timers.prog = 0; if (!ui.prog) return; if (isOpen() && !pageHidden()) pollProg(); else schedProg(); }, 1000);
  }
  function progPop() {
    const pr = ui.prog; if (!pr) return '';
    const g = ui.photo.prebuild || { total: 0, done: 0, failed: 0, state: 'idle' }, d = g.done + g.failed;
    let line, sub = '';
    if (g.state === 'idle') line = g.total > 0 ? fmt(tr(T('다 그렸습니다 · 실패 {f}장(이름만 표시)', 'All drawn · {f} failed (names shown)')), { f: num(g.failed) }) : tr(T('그릴 사진이 없습니다', 'Nothing to draw'));
    else {
      line = fmt(tr(T('사진 만드는 중 {d} / {t}장', 'Making pictures {d} / {t}')), { d: num(g.done), t: num(g.total) });
      const a = pr.at[0], b = pr.at[pr.at.length - 1];
      if (g.state === 'paused-raid') sub = tr(T('레이드 중 — 끝나면 이어서', 'In a raid — continues afterwards'));
      else if (g.state === 'waiting-game') sub = tr(T('게임을 메인 메뉴에 두면 이어서', 'Continues while the game sits at the main menu'));
      else if (a && b && b.d > a.d && b.t > a.t) sub = fmt(tr(T('약 {m}분 남음', 'About {m} min left')), { m: Math.max(1, Math.ceil((g.total - d) / ((b.d - a.d) / (b.t - a.t)) / 60000)) });
    }
    return `<div class="at-pprog" id="atPhotoProg" role="dialog" aria-live="polite" aria-label="${esc(tr(T('사진 만들기 진행', 'Picture progress')))}">
      <div class="at-pprog-h"><b>${esc(tr(T('사진', 'Pictures')))}</b><button class="at-x" data-at="photo|progclose" aria-label="${esc(tr(T('닫기 — 계속 그립니다', 'Close — keeps drawing')))}">×</button></div>
      <p class="at-num">${esc(line)}</p>${progBar(g)}${sub ? `<p class="at-hint">${esc(sub)}</p>` : ''}</div>`;
  }
  const num = n => (+n || 0).toLocaleString('en-US');
  const mb = b => ((+b || 0) / 1048576).toFixed(1);
  // 진행 글(설정 칸·진행 팝업 같이 씀)
  function progText(p) {
    const g = p.prebuild || { total: 0, done: 0, failed: 0, state: 'idle' };
    if (!p.on) return tr(T('꺼짐 — 이름만 표시', 'Off — names only'));
    if (g.state === 'paused-raid') return tr(T('레이드 중 — 끝나면 이어서 그립니다', 'In a raid — continues afterwards'));
    if (!p.client) return tr(T('게임을 메인 메뉴에 두면 그립니다(Gravity 클라이언트 필요)', 'Drawn while the game sits at the main menu (needs the Gravity client)'));
    if (g.total > 0 && g.done + g.failed < g.total) return fmt(tr(T('게임이 그리는 중 · {d} / {t}장', 'The game is drawing · {d} / {t}')), { d: num(g.done), t: num(g.total) });
    return tr(T('게임 연결됨 · 그릴 사진 없음', 'Game connected · nothing to draw'));
  }
  const progBar = g => g && g.total > 0 ? `<div class="at-prog" role="progressbar" aria-valuemin="0" aria-valuemax="${g.total}" aria-valuenow="${g.done}"><i style="width:${Math.round(g.done * 100 / g.total)}%"></i></div>` : '';
  function photoPanel() {
    const p = ui.photo, g = p.prebuild || { total: 0, done: 0, failed: 0, state: 'idle' }, busy = g.state !== 'idle' && g.total > 0;
    // 그리는 동안은 3초마다 진행만 다시 읽는다(설정 탭을 볼 때만)
    if (p.on && busy && !timers.ph) timers.ph = setTimeout(() => { timers.ph = 0; if (!isOpen() || ui.tab !== 'opts' || pageHidden()) return; refreshPhoto(); }, 3000);
    const jpg = p.format !== 'png';
    const fmtBtn = (f, label, note) => `<button class="at-fmtc" data-at="photo|fmt|${f}" aria-pressed="${(f === 'jpg') === jpg}"><b>${esc(tr(label))}</b><span>${esc(tr(note))}</span></button>`;
    const sw = (act, on, label, note) => `<div class="at-popt"><button class="at-btn" data-at="photo|${act}" aria-pressed="${!!on}">${esc(on ? tr(T('켬', 'On')) : tr(T('끔', 'Off')))}</button><span>${esc(tr(label))}${note ? `<small>${esc(tr(note))}</small>` : ''}</span></div>`;
    const confirm = p.confirm ? `<div class="at-pconfirm" role="alertdialog" aria-label="${esc(tr(T('사진 모두 비우기', 'Clear all pictures')))}">
        <p>${esc(fmt(tr(T('사진 {n}장({mb}MB)을 지웁니다. 되돌릴 수 없습니다.', 'Deletes {n} pictures ({mb} MB). This cannot be undone.')), { n: num(p.files), mb: mb(p.bytes) }))}</p>
        <label><input type="checkbox" data-at-in="clearoff"${p.clearOff ? ' checked' : ''}> ${esc(tr(T('사진 그리기도 끄기', 'Also stop drawing pictures')))}</label>
        <div class="at-photo-btns">${btn('photo|clearyes', esc(tr(T('지우기', 'Delete'))), 'danger')}${btn('photo|clearno', esc(tr(T('취소', 'Cancel'))))}</div></div>` : '';
    return `<section class="at-panel"><header>${esc(tr(T('사진', 'Pictures')))}</header>
      <div class="at-photo-row"><button class="at-btn" data-at="photo|toggle" aria-pressed="${p.on}">${esc(p.on ? tr(T('켬', 'On')) : tr(T('끔', 'Off')))}</button>
      ${p.on ? btn('preload', esc(ui.preloading ? tr(T('요청하는 중…', 'Asking…')) : tr(T('모든 장비 사진 미리 그리기', 'Draw every gear picture now'))), 'primary', ui.preloading ? ' disabled' : '') : ''}</div>
      ${busy || p.on ? `<button class="at-pstatus" data-at="photo|progopen"${busy ? '' : ' disabled'}>${esc(progText(p))}</button>${p.on && busy ? progBar(g) : ''}` : `<p class="at-hint">${esc(progText(p))}</p>`}
      <p class="at-hint">${esc(tr(T('미리 그리기는 세트에 넣을 수 있는 장비와 옷 전부를 한 번에 요청합니다. 이미 있는 사진은 다시 그리지 않습니다.', 'Draw-now asks for every piece of gear and clothing a set can use in one go. Pictures you already have are not redrawn.')))}</p>
      <h4 class="at-psub">${esc(tr(T('사진 형식', 'Picture format')))}</h4>
      <div class="at-fmt" role="group" aria-label="${esc(tr(T('사진 형식', 'Picture format')))}">
        ${fmtBtn('jpg', T('JPEG 75% (추천)', 'JPEG 75% (recommended)'), T('용량 약 1/9 · 촘촘한 무늬에 아주 약한 번짐 · 바탕색이 사진에 들어감', 'About 1/9 the size · very slight blur on fine patterns · the background colour is baked in'))}
        ${fmtBtn('png', T('PNG 원본', 'Original PNG'), T('손실 없음 · 투명 바탕 · 용량 큼', 'Lossless · transparent background · large files'))}
      </div>
      <p class="at-hint at-num">${esc(fmt(tr(T('사진 {n}장 · {mb}MB', '{n} pictures · {mb} MB')), { n: num(p.files), mb: mb(p.bytes) }))}</p>
      ${sw('auto', p.autoPrebuild, T('게임을 켤 때 빠진 사진 자동으로 그리기', 'Draw missing pictures when the game starts'), T('켜면 게임 메모리를 더 씁니다(순정 전체 약 0.8GB)', 'Uses more game memory while drawing (about 0.8 GB for every vanilla item)'))}
      ${sw('clearstart', p.clearOnStart, T('서버를 켤 때마다 사진 비우기(저장해 두지 않음)', 'Empty the pictures every time the server starts (keep nothing)'))}
      <div class="at-photo-btns">${btn('photo|rebuild', esc(tr(T('지우고 다시 만들기', 'Clear and rebuild'))), '', p.client ? '' : ` disabled title="${esc(tr(T('게임을 메인 메뉴에 두면 누를 수 있습니다', 'Keep the game at the main menu first')))}"`)}${btn('photo|clear', esc(tr(T('모두 비우기', 'Clear all'))), 'link danger')}</div>
      ${confirm}</section>`;
  }
  // 이름표로 넣기(2.0.6부터 고르는 기능): 정한 적이 없으면, 이름표를 직접 바꿔 두었거나 전에 이름표로 들어온 세트가 있을 때만 켜진 것으로 본다(서버 TagImport와 같은 규칙)
  const tagOn = () => { const a = peek(); return typeof a.tagOn === 'boolean' ? a.tagOn : (typeof a.tag === 'string' && a.tag !== '' && a.tag !== 'AT ') || sets().some(s => s && String(s.source || '').startsWith('tag:')); };
  function optsTab() {
    const tip = `<section class="at-panel"><button class="at-grp-h" data-at="tip" aria-expanded="${ui.tipOpen}"><i class="at-chev" aria-hidden="true"></i>${esc(tr(T('이름으로 자동 넣기', 'Import by name')))}</button>
      ${ui.tipOpen ? `<div class="at-photo-row"><label class="at-switch"><button class="at-tog${tagOn() ? ' on' : ''}" data-at="tagon" role="switch" aria-checked="${tagOn()}"><i></i></button><span>${esc(tr(T('"AT "로 시작하는 게임 프리셋을 세트로 넣기', 'Turn game builds that start with "AT " into sets')))}</span></label></div><p class="at-hint">${esc(tr(T('게임 안 AppleTree 창(F12)에서 프리셋을 골라 넣는 편이 쉽습니다. 이 스위치를 켜면 창 없이 이름만으로 넣습니다. 예: "AT USEC T5 AKM"은 USEC 5티어에 AKM 세트로 들어가고, 같은 이름으로 다시 저장하면 장비만 바뀝니다.', 'The in-game AppleTree window (F12) is the easier way to add a build. With this on, the name alone is enough: "AT USEC T5 AKM" becomes the set AKM for USEC tier 5, and saving it again under the same name only updates the gear.')))}</p>` : ''}</section>`;
    const off = `<section class="at-panel"><header>${esc(tr(T('AppleTree 끄기', 'Turn off AppleTree')))}</header><p class="at-hint">${esc(tr(T('세트 입히기, 사진 그리기, 게임 세트 가져오기가 모두 멈춥니다. 만들어 둔 세트는 지우지 않습니다.', 'Stops dressing bots, drawing pictures and importing game builds. Your sets are kept.')))}</p><div class="at-photo-btns">${btn('feature|off', esc(tr(T('AppleTree 끄기', 'Turn off AppleTree'))))}</div></section>`;
    const win = `<section class="at-panel"><header>${esc(tr(T('게임 안 AppleTree 창', 'In-game AppleTree window')))}</header><p class="at-hint">${esc(tr(T('게임의 메인 메뉴나 은신처에서 내 장비 프리셋을 골라 봇에 체크하는 창입니다. F12 › Gravity › AppleTree의 "AppleTree window(AppleTree 창)"에서 열고, 바로 아래 칸에 단축키를 정하면 그 키로 켜고 끕니다. 저장하지 않은 체크는 창을 꺼도 남습니다. AppleTree를 꺼 두면 단축키는 듣지 않습니다.', 'A window in the main menu and hideout for putting your own gear presets on bots. Open it from F12 › Gravity › AppleTree, under "AppleTree window". Set a key in the box below it to open and close the window with that key. Unsaved ticks stay while it is closed. The key does nothing while AppleTree is off.')))}</p></section>`;
    return photoPanel() + win + packsPanel(true) + tip + off;
  }

  const KEEP_SCROLL = ['.pv-body', '.pv-c.c1', '.pv-c.c2', '.pv-c.c3', '.pv-scroll', '.at-pop-main', '.at-pop-f', '.at-insp', '.at-gscroll', '.at-sets'];
  function keepScroll() {
    try {
      if (typeof document === 'undefined' || !document.querySelector) return;
      const keep = [];
      for (const q of KEEP_SCROLL) { const el = document.querySelector('.at ' + q); if (el && (el.scrollTop || el.scrollLeft)) keep.push([q, el.scrollTop, el.scrollLeft]); }
      if (keep.length) queueMicrotask(() => { for (const [q, t, l] of keep) { const el = document.querySelector('.at ' + q); if (el) { el.scrollTop = t; el.scrollLeft = l; } } });
    } catch (_) { }
  }
  function offPage() {
    const n = sets().length, li = o => `<li>${esc(tr(o))}</li>`;
    return `<div class="at"><section class="at-panel at-off"><header>${esc(tr(T('AppleTree가 꺼져 있습니다', 'AppleTree is off')))}</header>
      <p>${esc(tr(T('직접 맞춘 장비 세트를 봇에게 입히는 기능입니다. 꺼져 있는 동안 봇 장비는 지금처럼 Gravity가 조립합니다.', 'AppleTree dresses bots in gear sets you put together. While it is off, Gravity keeps building bot gear as usual.')))}</p>
      <ul>${li(T('헬멧부터 총 부품, 조끼 안 물건까지 한 벌로 맞춥니다.', 'Put together a full outfit, from the helmet to weapon parts and what sits in the rig.'))}${li(T('게임에 저장해 둔 장비·무기 세트를 그대로 가져옵니다. 게임 안 창에서 바로 봇에 체크할 수도 있습니다.', 'Bring in the equipment and weapon builds you saved in the game, or tick bots for them in the in-game window.'))}${li(T('어느 봇이 몇 티어에서 얼마나 자주 입을지 정합니다.', 'Choose which bots wear it, at which tier, and how often.'))}</ul>
      ${n ? `<p class="at-hint">${esc(fmt(tr(T('만들어 둔 세트 {n}개는 그대로 있습니다.', 'Your {n} saved sets are still here.')), { n }))}</p>` : ''}
      <div class="at-photo-btns">${btn('feature|on', esc(tr(T('AppleTree 켜기', 'Turn on AppleTree'))), 'primary')}${btn('pventer', esc(tr(T('봇 미리보기만 열기', 'Open bot preview only'))))}</div>
      <p class="at-hint">${esc(tr(T('켠 뒤 위의 저장을 눌러야 게임에 적용됩니다.', 'Press Save at the top afterwards to apply it in the game.')))}</p></section></div>`;
  }
  /* ---------- 봇 미리보기(2.0.6): 저장된 설정으로 봇을 뽑아 표·티어 종합·자세히로 보여 주고, 마음에 드는 봇을 세트로 복사 ---------- */
  // 뽑기는 서버(gear/preview)가 레이드와 같은 길로 한다. 여기서는 받은 것만 그린다. 설정이 바뀌면 다시 뽑아야 반영된다.
  const PV_ALL = [1, 2, 3, 4, 5, 6, 7];
  ui.pv = { roles: null, real: {}, role: '', tiers: null, kit: 'mix', data: null, sums: {}, view: 'all', shut: {}, open: {}, sel: -1, busy: false, err: '', copy: null, seq: 0, fold: null, big: null };
  const pvBig = () => { if (ui.pv.big == null) ui.pv.big = !!lsGet('appletree.pvbig', false); return ui.pv.big; };
  const pvFold = () => ui.pv.fold || (ui.pv.fold = Object.assign({}, lsGet('appletree.pvfold', {})));
  async function pvFetch(path, body) {
    const init = body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) };
    try {
      let r = await fetch('/health/gravity/api/gear/' + path, init).catch(() => null);
      if (!r || r.status === 404) r = await fetch('api/gear/' + path, init);
      const j = await r.json().catch(() => ({})); if (!r.ok && !j.error) j.error = 'HTTP ' + r.status; return j;
    } catch (e) { return { error: String((e && e.message) || e) }; }
  }
  // 서버 글 "한국어 / English" 가운데 지금 언어만
  const pvErr = e => { const p = String(e || '').split(' / '); return p.length === 2 ? tr(T(p[0], p[1])) : String(e || ''); };
  async function pvRoles() {
    const p = ui.pv; if (p.roles || p.loading) return; p.loading = true;
    const r = await pvFetch('preview/roles'); p.loading = false;
    p.roles = r && !r.error && Array.isArray(r.roles) ? r.roles : []; p.real = (r && r.real) || {};
    if (r && r.error) p.err = pvErr(r.error);
    if (!p.role) pvPick(lsGet('appletree.pvrole', 'usec'));
    if (isOpen()) H.rerender();
  }
  // 봇을 바꾸면 티어는 그 봇이 실제로 자주 받는 것(5% 넘는 것 가운데 많은 순 3개)으로 시작
  function pvPick(role) {
    const p = ui.pv, l = p.roles || []; p.role = l.includes(role) ? role : l.includes('usec') ? 'usec' : l[0] || '';
    const rl = p.real[p.role] || []; const top = rl.map((v, i) => [i + 1, v]).filter(x => x[1] >= .05).sort((a, b) => b[1] - a[1]).slice(0, 3).map(x => x[0]).sort();
    p.tiers = top.length ? top : [4, 5, 6]; pvClear(); lsSet('appletree.pvrole', p.role);
  }
  function pvClear() { const p = ui.pv; p.data = null; p.sums = {}; p.sel = -1; p.view = 'all'; p.err = ''; p.copy = null; p.seq++; p.busy = false; }
  async function pvRoll() {
    const p = ui.pv; if (p.busy || !p.role) return; pvClear(); p.busy = true; const seq = p.seq; H.rerender();
    const r = await pvFetch('preview', { role: p.role, tiers: p.tiers, n: Math.max(10, p.tiers.length), kit: p.kit });
    if (seq !== p.seq) return; p.busy = false;
    if (!r || r.error) p.err = pvErr(r && r.error) || tr(T('서버가 답하지 않았습니다', 'The server did not answer'));
    else { p.data = r; if (Array.isArray(r.real)) p.real[p.role] = r.real; pvSums(seq); }
    if (isOpen()) H.rerender();
  }
  async function pvSums(seq) {
    const p = ui.pv;
    for (const t of p.tiers.slice()) {
      const r = await pvFetch('preview/sum', { role: p.role, tier: t, kit: p.kit }); if (seq !== p.seq) return;
      p.sums[t] = r && !r.error ? r : { error: pvErr(r && r.error) }; if (isOpen()) H.rerender();
    }
  }
  const pvChanged = () => { try { return JSON.stringify(H.state()) !== JSON.stringify(H.saved()); } catch (_) { return false; } };

  /* 봇 하나의 장비 읽기 */
  const pvItems = (b, k) => { const v = b && b.slots && b.slots[k]; return v && Array.isArray(v.items) && v.items.length ? v.items : null; };
  const pvBelt = b => { const l = pvItems(b, 'ArmBand'); return l && belts().has(l[0]._tpl) ? l : null; };
  const pvAcOf = tpl => +((ui.briefs[tpl] || {}).ac) || 0;
  const pvAc = l => Math.min(6, Math.max(0, ...pvInner(l).map(i => pvAcOf(i._tpl))));
  // 입은 것만(격자 안 물건과 그 부품은 뺀다)
  function pvInner(l) { if (!l) return []; const skip = new Set(l.filter(i => i.location).map(i => i._id)); for (let n = 0, g = 1; g && n < 20; n++) { g = 0; for (const i of l) if (!skip.has(i._id) && skip.has(i.parentId)) { skip.add(i._id); g = 1; } } return l.filter(i => !skip.has(i._id)); }
  const pvPlate = (l, side) => { const i = pvInner(l).find(x => new RegExp('^' + side + '_plate', 'i').test(x.slotId || '')); return i ? pvAcOf(i._tpl) : 0; };
  const PV_AMMO = /^(cartridges|patron_in_weapon|camora)/i;
  const pvAmmo = l => [...new Set(pvInner(l).filter(i => PV_AMMO.test(i.slotId || '')).map(i => i._tpl))];
  const pvGun = b => pvItems(b, 'FirstPrimaryWeapon') || pvItems(b, 'SecondPrimaryWeapon') || pvItems(b, 'Holster');
  const pvVest = b => { const a = pvItems(b, 'ArmorVest'); return a && pvAc(a) ? a : pvItems(b, 'TacticalVest'); };
  const pvLoot = l => l ? l.filter(i => i.location && i.parentId === l[0]._id) : [];
  // 관통 → 뚫는 등급(관통 10마다 한 클래스로 어림, 도움말에 적음)
  const pvPen = pen => Math.max(1, Math.min(6, Math.floor((+pen || 0) / 10)));
  const pvCls = n => fmt(tr(T('{n}클래스', 'Class {n}')), { n });
  const pvBox = (n, text) => `<span class="pv-cl c${n < 3 ? 1 : n < 5 ? 2 : 3}">${esc(text)}</span>`;
  const pvNone = (cls, label) => `<span class="pv-none ${cls || ''}">${esc(label || tr(T('없음', 'Empty')))}</span>`;
  const pvTier = t => `<b class="pv-t">T${t}</b>`;
  const pvPic = (l, cls) => `<span class="pv-ph ${cls || ''}">${photo(pvInner(l), 'slot') || photo(one(l[0]._tpl), 'slot') || ''}</span>`;
  const pvMini = tpl => `<i class="pv-mini">${photo(one(tpl), 'mini') || ''}</i>`;
  const pvCloth = id => (ui.clothList || []).find(c => c.id === id) || null;
  // 이름 없는 게임 옷은 usec_upper_acu 같은 원래 이름으로 온다 → "USEC ACU"
  const pvClothName = id => { const c = pvCloth(id), n = c ? String(clothLabel(c)) : ''; if (!n || n === id) return tr(T('이 봇의 옷', 'Default outfit'));
    return /^(usec|bear|scav|wild)[_ ]/i.test(n) ? n.replace(/^(usec|bear|scav|wild)/i, w => w.toUpperCase()).replace(/[_ ](upper|lower|body|feet)(?=[_ ]|$)/i, '').replace(/_/g, ' ') : n; };
  const pvClothPic = id => { const st = id ? clothState(id) : null; return st && (st.state === 'ready' || st.state === 'asking' || ui.photo.client) ? photoHtml(st, 'slot') : ''; };
  const pvN = n => fmt(tr(T('{n}명', '{n}')), { n });
  const pvBots = n => fmt(tr(T('{n}명', '{n} bots')), { n });
  const pvThings = n => n ? fmt(tr(n === 1 ? T('물건 {n}개', '{n} item') : T('물건 {n}개', '{n} items')), { n }) : tr(T('비어 있음', 'Empty'));

  /* 고르기 줄 */
  function pvPickBox() {
    const p = ui.pv, have = new Set(p.roles || []), G = roleGroups().map(g => ({ name: g.name, ids: g.ids.filter(id => have.has(id)) })).filter(g => g.ids.length), gi = Math.max(0, G.findIndex(g => g.ids.includes(p.role)));
    const b = (at, on, label, small) => `<button data-at="${at}" aria-pressed="${!!on}">${esc(label)}${small ? `<small class="at-num">${esc(small)}</small>` : ''}</button>`;
    const real = p.real[p.role] || [], allT = p.tiers.length === 7, noSets = p.data && Array.isArray(p.data.noSets) ? p.data.noSets : [];
    const row = (label, inner) => `<div class="pv-row"><b>${esc(tr(label))}</b><div>${inner}</div></div>`;
    const kits = [['mix', T('실제 레이드처럼 섞어서', 'Mixed, as in a raid')], ['gravity', T('Gravity 장비만', 'Gravity gear only')]].concat(featureOn() ? [['sets', T('AppleTree 세트만', 'AppleTree sets only')]] : []);
    const kitHint = p.kit === 'gravity' ? T('세트를 입히지 않고 Gravity가 조립한 장비만 봅니다.', 'Shows only gear built by Gravity, without sets.')
      : p.kit === 'sets' ? T('배치한 세트만 봅니다. 세트를 놓지 않은 티어는 나오지 않습니다.', 'Shows only the sets you placed. Tiers without a set are left out.')
        : T('저장된 배치 비율 그대로 세트와 Gravity 장비가 섞여 나옵니다.', 'Sets and Gravity gear come out at the share you saved.');
    const loot = (() => { let v = 'auto'; try { v = H.state().gear.bagLoot || 'auto'; } catch (_) { } return v === 'empty' ? T('모든 봇이 가방을 비우고 나옵니다.', 'Every bot spawns with an empty backpack.') : v === 'loot' ? T('모든 봇이 가방에 물건을 넣고 나옵니다.', 'Every bot spawns with items in its backpack.') : T('자동입니다. ORBIT이 있으면 PMC만 가방을 비우고, 없으면 모두 물건을 넣고 나옵니다.', 'Automatic: with ORBIT installed PMCs carry empty backpacks, otherwise everyone carries items.'); })();
    return `<section class="at-panel pv-pick">
      ${row(T('봇', 'Bot'), `<div class="pv-seg">${G.map((g, i) => b('pvgrp|' + g.ids[0], i === gi, tr(g.name), String(g.ids.length))).join('')}</div>${G[gi] && G[gi].ids.length > 1 ? `<div class="pv-seg sub">${G[gi].ids.map(id => b('pvrole|' + id, id === p.role, roleLabel(id))).join('')}</div>` : ''}`)}
      ${row(T('티어', 'Tier'), `<div class="pv-seg eq">${PV_ALL.map(t => b('pvtier|' + t, p.tiers.includes(t), 'T' + t, real[t - 1] >= .005 ? Math.round(real[t - 1] * 100) + '%' : '')).join('')}${b('pvtier|all', allT, tr(T('전체', 'All')))}</div><p>${esc(tr(T('여러 개를 함께 고를 수 있습니다. %는 지금 레벨에서 이 봇이 실제로 받는 티어입니다.', 'Pick as many as you like. The % is how often this bot really gets that tier at your level.')))}</p>`)}
      ${row(T('장비', 'Gear'), `<div class="pv-seg">${kits.map(([k, l]) => b('pvkit|' + k, p.kit === k, tr(l))).join('')}</div><p>${esc(tr(kitHint))}${p.kit === 'mix' && featureOn() && noSets.length ? ' ' + esc(fmt(tr(T('세트가 없는 티어: {t}', 'Tiers without a set: {t}')), { t: noSets.map(t => 'T' + t).join(', ') })) : ''}</p>`)}
      ${row(T('가방 물건', 'Backpack'), `<div class="pv-bag"><p>${esc(tr(loot))} ${esc(tr(T('세트를 입은 봇은 세트에서 고른 대로 나옵니다.', 'Bots in a set follow what the set says.')))}</p><button class="at-btn" data-nav="roles">${esc(tr(T('봇 가방 설정 열기', 'Open backpack setting')))}</button></div>`)}
    </section>`;
  }

  /* 봇 표 */
  function pvStrip(b, cols) {
    const h = pvAc(pvItems(b, 'Headwear')), v = pvVest(b), f = pvPlate(v, 'front'), k = pvPlate(v, 'back'), a = pvAc(v);
    const cl = (n, l) => n ? pvBox(n, tr(l) + ' ' + pvCls(n)) : pvNone('in', tr(l) + ' ' + tr(T('없음', 'none')));
    const am = pvAmmo(pvGun(b)).map(id => { const q = ui.briefs[id] || {}; return `<span class="pv-am"><b>${esc(bname(id))}</b>${pvBox(pvPen(q.pen), tr(T('관통', 'Pen')) + ' ' + (+q.pen || 0))}<em>${esc(fmt(tr(T('{n}클래스까지 뚫음', 'Beats up to class {n}')), { n: pvPen(q.pen) }))}</em><em>${esc(tr(T('피해', 'Damage')))} ${Math.round(+q.dmg || 0)}</em></span>`; }).join('');
    return `<tr class="pv-strip"><td colspan="${cols - 1}"><div><b>${esc(tr(T('방탄 등급', 'Armor')))}</b><span>${cl(h, T('헬멧', 'Helmet'))}${f || k ? cl(f, T('앞판', 'Front')) + cl(k, T('뒤판', 'Back')) : cl(a, T('몸', 'Body'))}</span><b>${esc(tr(T('탄약', 'Ammo')))}</b><span>${am || pvNone('in')}</span></div></td></tr>`;
  }
  function pvTable() {
    const p = ui.pv, bots = p.data.bots, belt = beltOn(), ts = [...new Set(bots.map(b => b.tier))], nset = bots.filter(b => b.set).length;
    const heads = [T('번호', 'No.'), T('어디서 온 장비', 'Gear from'), T('주무기', 'Primary'), T('방탄복', 'Armor'), T('헬멧', 'Helmet'), T('조끼', 'Rig')].concat(belt ? [BELT] : [], [T('가방', 'Backpack'), T('옷', 'Clothing'), T('전체 보기', 'Full view')]);
    const cols = heads.length, show = p.view === 'all' ? ts : ts.filter(t => t === +p.view);
    const cell = (l, extra) => `<td>${l ? pvPic(l) + `<span class="pv-nm">${esc(bname(l[0]._tpl))}</span>${extra || ''}` : pvNone('cell')}</td>`;
    const src = b => b.set ? `<span class="pv-tag set">${esc(tr(T('AppleTree 세트', 'AppleTree set')))}</span><span class="pv-src">${esc(b.set)}</span>` : `<span class="pv-tag">${esc(tr(T('Gravity 장비', 'Gravity gear')))}</span>`;
    const rows = t => bots.map((b, i) => [b, i]).filter(([b]) => b.tier === t).map(([b, i]) => {
      const bag = pvItems(b, 'Backpack'), c = b.clothes || {};
      return `<tr><th scope="row" rowspan="2" class="at-num">${i + 1}</th><td>${src(b)}</td>${cell(pvGun(b))}${cell(pvItems(b, 'ArmorVest'))}${cell(pvItems(b, 'Headwear'))}${cell(pvItems(b, 'TacticalVest'))}${belt ? cell(pvBelt(b)) : ''}${cell(bag, bag ? `<em class="pv-in">${esc(pvThings(pvLoot(bag).length))}</em>` : '')}
        <td><div class="pv-cl2" title="${esc(pvClothName(c.body) + ' · ' + pvClothName(c.feet))}"><span class="pv-ph">${pvClothPic(c.body)}</span><span class="pv-ph">${pvClothPic(c.feet)}</span></div></td>
        <td class="pv-act">${btn('pvsee|' + i, esc(tr(T('자세히', 'Details'))))}${b.set ? `<small>${esc(tr(T('이미 세트', 'Already a set')))}</small>` : btn('pvcopy|' + i, esc(tr(T('세트로 복사', 'Copy to set'))), 'gold')}</td></tr>${pvStrip(b, cols)}`;
    }).join('');
    const grp = t => {
      const l = bots.filter(b => b.tier === t), shut = !!p.shut[t], s = l.filter(b => b.set).length, facts = [];
      if (shut) {
        if (featureOn()) facts.push(fmt(tr(T('AppleTree 세트 {n}명', 'AppleTree set {n}')), { n: s }), fmt(tr(T('Gravity 장비 {n}명', 'Gravity gear {n}')), { n: l.length - s }));
        const a = l.map(b => pvAc(pvVest(b))).filter(Boolean), pen = l.flatMap(b => pvAmmo(pvGun(b)).slice(0, 1)).map(id => +((ui.briefs[id] || {}).pen) || 0).filter(Boolean);
        if (a.length) { const lo = Math.min(...a), hi = Math.max(...a); facts.push(fmt(tr(T('방탄복 {r}클래스', 'Armor class {r}')), { r: lo === hi ? lo : lo + '~' + hi })); }
        if (pen.length) facts.push(fmt(tr(T('탄약 평균 관통 {n}', 'Average ammo pen {n}')), { n: Math.round(pen.reduce((x, y) => x + y, 0) / pen.length) }));
      }
      return `<tr class="pv-grp"><td colspan="${cols}"><div>${pvTier(t)}<span>${esc(pvBots(l.length))}</span>${facts.map(f => `<span>${esc(f)}</span>`).join('')}<button class="pv-f${shut ? ' go' : ''}" data-at="pvshut|${t}" aria-expanded="${!shut}">${esc(tr(shut ? T('펼치기', 'Expand') : T('접기', 'Collapse')))}</button></div></td></tr>${shut ? '' : rows(t) + pvTotal(t, cols)}`;
    };
    const tabsHtml = `<div class="pv-tabs">${[['all', tr(T('전체', 'All')), bots.length]].concat(ts.map(t => [String(t), 'T' + t, bots.filter(b => b.tier === t).length])).map(([k, l, n]) => `<button data-at="pvview|${k}" aria-pressed="${String(p.view) === k}">${esc(l)}<span>${esc(pvN(n))}</span></button>`).join('')}<i></i>${btn('pvshutall|1', esc(tr(T('모두 접기', 'Collapse all'))))}${btn('pvshutall|0', esc(tr(T('모두 펼치기', 'Expand all'))))}</div>`;
    return `<section class="at-panel pv-list"><header><b>${esc(roleLabel(p.role))}</b>${ts.map(pvTier).join('')}<span>${esc(fmt(tr(T('무작위 {n}명', '{n} random bots')), { n: bots.length }))}</span>${featureOn() ? `<span>${esc(fmt(tr(T('AppleTree 세트 {n}명', 'AppleTree set {n}')), { n: nset }))}</span><span>${esc(fmt(tr(T('Gravity 장비 {n}명', 'Gravity gear {n}')), { n: bots.length - nset }))}</span>` : ''}<i class="at-sp"></i>${btn('pvroll', esc(tr(T('다시 뽑기', 'Roll again'))), 'primary')}</header>${tabsHtml}
      <div class="pv-scroll"><table><colgroup><col class="n"><col class="s"><col class="w">${'<col>'.repeat(cols - 4)}<col class="a"></colgroup><thead><tr>${heads.map(h => `<th scope="col">${esc(tr(h))}</th>`).join('')}</tr></thead><tbody>${show.map(grp).join('')}</tbody></table></div></section>`;
  }

  /* 티어 종합: 서버가 100명을 뽑아 센 값 */
  function pvTotal(t, cols) {
    const p = ui.pv, x = p.sums[t], open = !!p.open[t], wrap = inner => `<tr class="pv-tot"><td colspan="${cols}">${inner}</td></tr>`;
    const head = small => `<header>${pvTier(t)}<strong>${esc(tr(T('이 티어의 장비 종합', 'Tier summary')))}</strong><span>${esc(small)}</span>${x && x.n ? `<button class="pv-f${open ? '' : ' go'}" data-at="pvopen|${t}" aria-expanded="${open}">${esc(tr(open ? T('접기', 'Collapse') : T('펼치기', 'Expand')))}</button>` : ''}</header>`;
    if (!x) return wrap(head(tr(T('계산하는 중…', 'Counting…'))));
    if (x.error || !x.n) return wrap(head(x.error || tr(T('이 티어에는 나오는 봇이 없습니다', 'No bots at this tier'))));
    const small = fmt(tr(T('{n}명을 뽑아 계산', 'From {n} bots')), { n: x.n }); if (!open) return wrap(head(small));
    const pens = (x.pen || []).filter(q => q[0] > 0 || q[1] > 0), all = pens.reduce((a, q) => a + q[2], 0), avg = i => all ? Math.round(pens.reduce((a, q) => a + q[i] * q[2], 0) / all) : 0, lim = i => pens.length ? [Math.min(...pens.map(q => q[i])), Math.max(...pens.map(q => q[i]))] : [0, 0];
    const beats = Array(7).fill(0); for (const q of pens) beats[pvPen(q[0])] += q[2]; beats[0] = Math.max(0, x.n - all);
    const row = (l, d) => { const s = d.reduce((a, y) => a + y, 0) || 1, m = Math.max(...d); return `<b>${esc(tr(l))}</b>` + d.map(v => { const q = Math.round(v / s * 100); return `<span class="${!v ? 'z' : v === m ? 'mx' : ''}"${v ? ` style="background:rgba(110,168,255,${(.05 + v / s * .5).toFixed(2)})"` : ''}>${v ? (q || '<1') + '%' : '·'}</span>`; }).join(''); };
    const li = (k, l) => { const g = ((x.top || {})[k] || []).slice(0, 3), cl = k === 'body' || k === 'feet';
      return `<div class="pv-top"><h6>${esc(tr(l))}</h6>${g.length ? g.map(([id, v]) => { const q = ui.briefs[id] || {}; return `<div><i>${cl ? pvClothPic(id) : k === 'ammo' || k === 'helm' || k === 'rig' || k === 'bag' ? photo(one(id), 'mini') : cardPhoto(id, 'mini')}</i><span>${esc(cl ? pvClothName(id) : bname(id))}${k === 'ammo' ? `<small>${esc(fmt(tr(T('관통 {p} · 피해 {d}', 'Pen {p} · Damage {d}')), { p: +q.pen || 0, d: Math.round(+q.dmg || 0) }))}</small>` : ''}</span><strong class="at-num">${Math.round(v / x.n * 100) || '<1'}%</strong></div>`; }).join('') : pvNone('cell')}</div>`; };
    wantBriefs(Object.entries(x.top || {}).filter(([k]) => k !== 'body' && k !== 'feet').flatMap(([, l]) => l.slice(0, 3).map(y => y[0])));
    const av = (l, i) => { const [lo, hi] = lim(i); return `<div><b>${esc(tr(l))}</b><strong class="at-num">${avg(i)}</strong><span>${esc(tr(T('가장 낮음', 'Lowest')))}<em class="at-num">${lo}</em></span><span>${esc(tr(T('가장 높음', 'Highest')))}<em class="at-num">${hi}</em></span></div>`; };
    return wrap(`${head(small)}<div class="pv-bd"><section><h5>${esc(tr(T('방탄과 탄약 등급', 'Armor and ammo class')))}<small>${esc(tr(T('밝을수록 자주 나옵니다', 'Brighter = more common')))}</small></h5>
      <div class="pv-mx"><b></b><span>${esc(tr(T('없음', 'None')))}</span>${[1, 2, 3, 4, 5, 6].map(n => `<span>${esc(pvCls(n))}</span>`).join('')}${row(T('헬멧', 'Helmet'), x.helmet)}${row(T('앞판', 'Front plate'), x.front)}${row(T('뒤판', 'Back plate'), x.back)}${row(T('탄약이 뚫는 등급', 'Ammo beats'), beats)}</div>
      <div class="pv-av">${av(T('평균 관통', 'Average pen'), 0)}${av(T('평균 피해', 'Average damage'), 1)}</div>
      <p class="pv-note">${esc(tr(T('뚫는 등급은 관통 수치 10마다 한 클래스로 어림한 값입니다. 거리와 내구도에 따라 달라집니다.', 'The class ammo beats is an estimate: one class per 10 penetration. Range and durability change it.')))}</p></section>
      <section><h5>${esc(tr(T('자주 나오는 장비와 옷', 'Common gear and clothing')))}</h5><div class="pv-g3">${li('weapon', T('주무기', 'Primary'))}${li('ammo', T('탄약', 'Ammo'))}${li('pistol', T('권총', 'Pistol'))}${li('helm', T('헬멧', 'Helmet'))}${li('armor', T('방탄복', 'Armor'))}${li('rig', T('조끼', 'Rig'))}${li('bag', T('가방', 'Backpack'))}${li('body', T('상의', 'Top'))}${li('feet', T('하의', 'Pants'))}</div></section></div>`);
  }

  /* 자세히 창: 작게(세 줄, 줄마다 스크롤) / 크게(아래로 내리는 한 장) */
  const PV_PARTS = [[T('조준', 'Aiming'), /^mod_(scope|mount|sight)/], [T('빛·레이저', 'Light, laser'), /^mod_(tactical|flash)/], [T('총구·총열', 'Muzzle, barrel'), /^mod_(muzzle|barrel|gas|handguard)/], [T('손잡이·개머리판', 'Grips, stock'), /^mod_(foregrip|bipod|pistol|stock)/], [T('몸통·탄창', 'Body, magazine'), /./]];
  const PV_KINDS = [['magazine', T('탄창', 'Magazines')], ['ammo', T('탄약', 'Ammo')], ['grenade', T('수류탄', 'Grenades')], ['med', T('의약품', 'Medical')], ['stim', T('주사기', 'Injectors')], ['food', T('음식·음료', 'Food, drink')], ['weapon', T('무기', 'Weapons')], ['mod', T('총 부품', 'Weapon parts')], ['key', T('열쇠·카드', 'Keys, cards')], ['etc', T('기타', 'Other')]];
  const pvKind = tpl => { const k = (ui.briefs[tpl] || {}).kind; return k === 'ammobox' ? 'ammo' : k === 'melee' ? 'weapon' : PV_KINDS.some(x => x[0] === k) ? k : 'etc'; };
  const PV_POCK = { '557ffd194bdc2d28148b457f': T('기본 주머니', 'Standard pockets'), '627a4e6b255f7527fb05a0f6': T('기본 주머니 (특수 칸 포함)', 'Standard pockets (with special slots)'), '65e080be269cbd5c5005e529': T('넓은 주머니', 'Wide pockets'), '5af99e9186f7747c447120b8': T('큰 주머니', 'Large pockets'), '60c7272c204bc17802313365': T('긴 주머니', 'Long pockets') };
  function pvGrid(l) {
    const root = l[0], gi = ui.gridInfo[root._tpl]; if (!gi) { loadGrids(root._tpl); return { html: '', cells: 0, used: 0, shape: '' }; }
    const lay = layoutOf(gi), sizes = new Map(); let cells = 0, used = 0;
    const boxes = gi.grids.map(g => {
      cells += g.h * g.v; const sz = `${g.h}×${g.v}`; sizes.set(sz, (sizes.get(sz) || 0) + 1);
      const put = l.filter(i => i.parentId === root._id && i.slotId === g.name && i.location).map(i => {
        const [w, h] = dimsOf(i._tpl, rotOf(i.location)), n = i.upd && +i.upd.StackObjectsCount > 1 ? +i.upd.StackObjectsCount : 0; used += w * h;
        const sub = subIds(l, i._id), tree = l.filter(x => sub.has(x._id) && (x === i || !x.location)).map(x => x === i ? { _id: x._id, _tpl: x._tpl } : x);
        return `<span class="pv-gi" style="left:calc(${+i.location.x || 0} * var(--gc));top:calc(${+i.location.y || 0} * var(--gc));width:calc(${w} * var(--gc));height:calc(${h} * var(--gc))" title="${esc(bname(i._tpl))}">${photo(tree, 'grid') || photo(one(i._tpl), 'grid') || ''}${n ? `<em class="at-num">${n}</em>` : ''}</span>`;
      }).join(''), at = lay && lay[g.name];
      return `<div class="pv-gb"${at ? ` style="left:calc(${at.x} * var(--gc));top:calc(${at.y} * var(--gc));width:calc(${g.h} * var(--gc));height:calc(${g.v} * var(--gc))"` : ` style="width:calc(${g.h} * var(--gc));height:calc(${g.v} * var(--gc))"`}>${put}</div>`;
    }).join('');
    const shape = [...sizes].slice(0, 4).map(([s, n]) => fmt(tr(T('{s} 칸 {n}개', '{n} of {s}')), { s, n })).join(' · ');
    return { html: `<div class="pv-gs${lay ? ' lay' : ''}"${lay ? ` style="width:calc(${lay._w} * var(--gc));height:calc(${lay._h} * var(--gc))"` : ''}>${boxes}</div>`, cells, used, shape };
  }
  function pvDialog() {
    const p = ui.pv, b = p.data && (p.data.bots || [])[p.sel]; if (!b) return '';
    const big = pvBig(), fold = pvFold(), WPN = new Set(['FirstPrimaryWeapon', 'SecondPrimaryWeapon', 'Holster', 'Scabbard']);
    const head = (l, n, right) => `<div class="pv-bh"><b>${esc(l)}</b><span data-fit="2">${esc(n)}</span>${right || ''}</div>`;
    const empty = l => `<div class="pv-b no"><div class="pv-bh"><b>${esc(l)}</b></div>${pvNone('big')}</div>`;
    const armorTag = l => { const n = pvAc(l); return n ? `<em>${pvBox(n, tr(T('방탄', 'Armor')) + ' ' + pvCls(n))}</em>` : ''; };
    const part = (i, name, tag) => `<div class="pv-pt" title="${esc(bname(i._tpl))}">${pvMini(i._tpl)}<span><b>${esc(name)}</b><u data-fit="2">${esc(bname(i._tpl))}</u></span>${tag || ''}</div>`;
    const gun = (k, l) => {
      const it = pvItems(b, k); if (!it) return empty(l);
      const left = pvInner(it).filter((i, n) => n && !PV_AMMO.test(i.slotId || '')), am = pvAmmo(it);
      left.sort((x, y) => KIND_ORDER.indexOf(kindKey(x.slotId)) - KIND_ORDER.indexOf(kindKey(y.slotId)));
      const groups = PV_PARTS.map(([n, rx]) => { const g = []; for (let i = 0; i < left.length;) if (rx.test(kindKey(left[i].slotId))) g.push(left.splice(i, 1)[0]); else i++; return g.length ? `<section style="--n:${g.length}"><h5><span>${esc(tr(n)).replace('·', '·<wbr>')}</span><em>${g.length}</em></h5><div>${g.map(i => part(i, kindName(kindKey(i.slotId)))).join('')}</div></section>` : ''; }).join('');
      return `<div class="pv-b gun">${head(l, bname(it[0]._tpl))}<div class="pv-gun"><div class="pv-gl">${pvPic(it, 'box')}${am.length ? `<div class="pv-ld"><b>${esc(tr(T('장전된 탄약', 'Loaded ammo')))}</b>${am.map(id => { const q = ui.briefs[id] || {}; return `<div>${pvMini(id)}<span>${esc(bname(id))}<small>${esc(fmt(tr(T('관통 {p} · 피해 {d}', 'Pen {p} · Damage {d}')), { p: +q.pen || 0, d: Math.round(+q.dmg || 0) }))}</small></span></div>`; }).join('')}</div>` : ''}</div>${groups ? `<div class="pv-ps">${groups}</div>` : ''}</div></div>`;
    };
    const gear = (k, l, cls) => {
      const it = pvItems(b, k); if (!it || k === 'ArmBand' && pvBelt(b)) return empty(l);
      const ps = pvInner(it).filter((i, n) => n && !PV_AMMO.test(i.slotId || '') && (/plate/i.test(i.slotId || '') || !SOFT_RX.test(i.slotId || '')));
      const plate = i => { const n = pvAcOf(i._tpl), s = String(i.slotId || ''); return n ? pvBox(n, (/^front/i.test(s) ? tr(T('앞판', 'Front')) : /^back/i.test(s) ? tr(T('뒤판', 'Back')) : /side/i.test(s) ? tr(T('옆판', 'Side')) : '') + ' ' + pvCls(n)) : ''; };
      return `<div class="pv-b ${cls || ''}">${head(l, bname(it[0]._tpl), armorTag(it))}<div class="pv-gr">${pvPic(it, 'box')}${ps.length ? `<div class="pv-ps flat">${ps.map(i => part(i, slotLabel(i.slotId), plate(i))).join('')}</div>` : ''}</div></div>`;
    };
    const cloth = (id, l) => id ? `<div class="pv-b">${head(l, pvClothName(id))}<div class="pv-gr"><span class="pv-ph box cloth">${pvClothPic(id)}</span></div></div>` : empty(l);
    const store = (it, l) => {
      if (!it) return empty(l);
      const inn = pvLoot(it), g = pvGrid(it), cnt = new Map(), n1 = i => i.upd && +i.upd.StackObjectsCount > 1 ? +i.upd.StackObjectsCount : 1; inn.forEach(i => cnt.set(i._tpl, (cnt.get(i._tpl) || 0) + n1(i)));
      const lists = PV_KINDS.map(([k, n]) => { const x = [...cnt].filter(([t]) => pvKind(t) === k); return x.length ? `<div><b>${esc(tr(n))}<em class="at-num">${x.reduce((a, y) => a + y[1], 0)}</em></b><ul>${x.map(([t, c]) => `<li>${esc(bname(t))}${c > 1 ? ` <em class="at-num">×${c}</em>` : ''}</li>`).join('')}</ul></div>` : ''; }).join('');
      const spare = [...new Set(it.filter(i => /^cartridges/i.test(i.slotId || '')).map(i => i._tpl))], nm = PV_POCK[it[0]._tpl] ? tr(PV_POCK[it[0]._tpl]) : bname(it[0]._tpl), pock = !!PV_POCK[it[0]._tpl] || it === pvItems(b, 'Pockets');
      return `<div class="pv-b in">${head(l, nm, `<em>${esc(pvThings(inn.length))}</em>`)}${pock ? '' : `<div class="pv-sp">${pvPic(it, 'box')}</div>`}${g.html ? `<h6>${esc(tr(T('칸 모양', 'Layout')))}<small>${esc(g.shape)}</small></h6><div class="pv-gw">${g.html}</div><p>${esc(fmt(tr(T('전체 {n}칸 중 {u}칸 사용', '{u} of {n} cells used')), { n: g.cells, u: g.used }))}</p>` : ''}${lists ? `<h6>${esc(tr(T('안에 든 것', 'Inside')))}</h6><div class="pv-ls">${lists}${spare.length ? `<div class="am"><b>${esc(tr(T('탄창 속 탄약', 'In magazines')))}</b><ul>${spare.map(t => `<li>${esc(bname(t))}</li>`).join('')}</ul></div>` : ''}</div>` : ''}</div>`;
    };
    let kg = 0, price = 0, ergo = 0, rec = 0;
    for (const [k, v] of Object.entries(b.slots || {})) for (const i of v.items || []) { const q = ui.briefs[i._tpl]; if (!q || k === 'Pockets' && i === v.items[0]) continue; const n = i.upd && +i.upd.StackObjectsCount > 1 ? +i.upd.StackObjectsCount : 1; kg += (+q.kg || 0) * n; price += (+q.price || 0) * n; }
    for (const i of pvInner(pvGun(b))) { const q = ui.briefs[i._tpl]; if (q) { ergo += +q.ergo || 0; rec += +q.recoil || 0; } }
    const v = pvVest(b), hC = pvAc(pvItems(b, 'Headwear')), fC = pvPlate(v, 'front'), kC = pvPlate(v, 'back'), aC = pvAc(v), am0 = pvAmmo(pvGun(b))[0];
    const armor = [hC && [hC, T('헬멧', 'Helmet')], fC && [fC, T('앞판', 'Front')], kC && [kC, T('뒤판', 'Back')], !fC && !kC && aC && [aC, T('몸', 'Body')]].filter(Boolean);
    const facts = [[T('무게', 'Weight'), kg.toFixed(1) + ' kg'], [T('가치', 'Value'), '₽' + won(price)], [T('총 인체공학', 'Gun ergonomics'), String(Math.round(ergo))], [T('총 부품 반동', 'Recoil from parts'), signed(rec, '%')], [T('방탄', 'Armor'), armor.length ? armor.map(([n, l]) => tr(l) + ' ' + pvCls(n)).join(' · ') : tr(T('없음', 'None'))]].concat(am0 ? [[T('탄약', 'Ammo'), ammoLabel(am0)]] : []);
    const sumHtml = `<div class="pv-kv">${facts.map(([l, x], i) => `<div><b>${esc(tr(l))}</b><span>${i === 4 && armor.length ? armor.map(([n, y]) => pvBox(n, tr(y) + ' ' + pvCls(n))).join('') : esc(x)}</span></div>`).join('')}</div>`;
    const floor = (k, l, cls, inner, line) => `<section class="pv-fl" id="pv-fl-${k}"><h4>${esc(tr(l))}${fold[k] && line ? `<small>${esc(line)}</small>` : ''}<button class="pv-f${fold[k] ? ' go' : ''}" data-at="pvfold|${k}" aria-expanded="${!fold[k]}">${esc(tr(fold[k] ? T('펼치기', 'Expand') : T('접기', 'Collapse')))}</button></h4>${fold[k] ? '' : `<div class="pv-fg ${cls}">${inner}</div>`}</section>`;
    const n = k => { const it = pvItems(b, k); return it ? bname(it[0]._tpl) : ''; }, line = ks => ks.map(n).filter(Boolean).join(' / ') || tr(T('없음', 'Empty')), L = k => tr((SLOTS.find(x => x[0] === k) || [k, T(k, k)])[1]);
    const w = floor('w', T('무기', 'Weapons'), '', gun('FirstPrimaryWeapon', tr(T('주무기', 'Primary'))) + gun('SecondPrimaryWeapon', tr(T('보조무기', 'Secondary'))) + gun('Holster', L('Holster')) + gear('Scabbard', tr(T('근접무기', 'Melee')), 'one'), line([...WPN]));
    const h = floor('h', T('머리', 'Head'), 'three', gear('Headwear', L('Headwear'), 'wide') + gear('FaceCover', L('FaceCover')) + gear('Earpiece', L('Earpiece')) + gear('Eyewear', L('Eyewear')), line(['Headwear', 'FaceCover', 'Earpiece', 'Eyewear']));
    const c = b.clothes || {}, m = floor('b', T('몸과 옷', 'Body and clothing'), 'three', gear('ArmorVest', L('ArmorVest'), 'wide') + cloth(c.body, tr(T('상의', 'Top'))) + cloth(c.feet, tr(T('하의', 'Pants'))) + gear('ArmBand', L('ArmBand')), line(['ArmorVest']));
    const s = floor('s', T('수납', 'Storage'), 'two', store(pvItems(b, 'TacticalVest'), L('TacticalVest')) + store(pvItems(b, 'Backpack'), L('Backpack')) + (beltOn() ? store(pvBelt(b), tr(BELT)) : '') + store(pvItems(b, 'Pockets'), L('Pockets')), line(['TacticalVest', 'Backpack']));
    const u = floor('u', T('요약', 'Summary'), 'sum', sumHtml, facts.map(([l, x]) => tr(l) + ' ' + x).join(' / '));
    const N = p.data.bots.length, name = fmt(tr(T('{n}번 봇', 'Bot {n}')), { n: p.sel + 1 });
    const jump = big ? `<nav>${[['w', T('무기', 'Weapons')], ['h', T('머리', 'Head')], ['b', T('몸과 옷', 'Body and clothing')], ['s', T('수납', 'Storage')], ['u', T('요약', 'Summary')]].map(([k, l]) => btn('pvjump|' + k, esc(tr(l)))).join('')}</nav>` : '';
    return `<div class="at-pop pv-pop"><div class="at-pop-back" data-at="pvclose"></div><div class="pv-dlg${big ? ' big' : ''}" role="dialog" aria-modal="true" aria-label="${esc(roleLabel(p.role) + ' ' + name)}"><header><strong>${esc(roleLabel(p.role))}</strong>${pvTier(b.tier)}<b>${esc(name)}</b><span class="pv-tag${b.set ? ' set' : ''}">${esc(b.set || tr(T('Gravity 장비', 'Gravity gear')))}</span><i class="at-sp"></i>${jump}<div class="pv-vw"><span>${esc(tr(T('보기', 'View')))}</span><button data-at="pvbig|0" aria-pressed="${!big}">${esc(tr(T('작게 보기', 'Compact')))}</button><button data-at="pvbig|1" aria-pressed="${big}">${esc(tr(T('크게 보기', 'Large')))}</button></div>${b.set ? '' : btn('pvcopy|' + p.sel, esc(tr(T('이 장비를 세트로 복사', 'Copy this gear to a set'))), 'gold')}${btn('pvstep|-1', esc(tr(T('이전 봇', 'Previous'))), '', N < 2 ? ' disabled' : '')}${btn('pvstep|1', esc(tr(T('다음 봇', 'Next'))), '', N < 2 ? ' disabled' : '')}${btn('pvclose', esc(tr(T('닫기', 'Close'))))}</header>
      <div class="pv-body">${big ? w + h + m + s + u : `<div class="pv-c c1">${w}</div><div class="pv-c c2">${h + m + u}</div><div class="pv-c c3">${s}</div>`}</div></div></div>`;
  }

  /* 세트로 복사 */
  function pvCopyBox() {
    const p = ui.pv, c = p.copy, b = c && p.data && (p.data.bots || [])[c.i]; if (!b) return '';
    const shell = (inner, foot) => `<div class="at-pop pv-pop"><div class="at-pop-back" data-at="pvcopyx"></div><div class="pv-dlg pv-cp" role="dialog" aria-modal="true"><header><strong>${esc(tr(T('세트로 복사', 'Copy to a set')))}</strong>${pvTier(b.tier)}<b>${esc(fmt(tr(T('{n}번 봇', 'Bot {n}')), { n: c.i + 1 }))}</b><i class="at-sp"></i>${btn('pvcopyx', esc(tr(T('닫기', 'Close'))))}</header>${inner}<footer>${foot}</footer></div></div>`;
    if (!featureOn()) return shell(`<p class="pv-cn">${esc(tr(T('AppleTree가 꺼져 있어 세트를 만들 수 없습니다. AppleTree를 켜면 이 봇의 장비를 세트로 가져올 수 있습니다.', 'AppleTree is off, so sets cannot be made. Turn it on to copy this gear into a set.')))}</p>`, btn('pvcopyx', esc(tr(T('취소', 'Cancel')))) + btn('pvon', esc(tr(T('AppleTree 켜기', 'Turn on AppleTree'))), 'primary'));
    const pick = (k, l) => `<label class="${c[k] ? 'on' : ''}"><input type="checkbox" data-at-in="pvcp|${k}"${c[k] ? ' checked' : ''}>${esc(tr(l))}</label>`;
    const who = [['later', tr(T('나중에 정하기', 'Decide later'))], ['here', fmt(tr(T('{r} T{t}에 바로 넣기', 'Use for {r} T{t} now')), { r: roleLabel(p.role), t: b.tier })], ['other', tr(T('다른 봇 고르기', 'Pick other bots'))]];
    const row = (l, inner) => `<div class="pv-row"><b>${esc(tr(l))}</b><div>${inner}</div></div>`;
    const full = sets().length >= 200;
    return shell(`<div class="pv-cpt">${['FirstPrimaryWeapon', 'ArmorVest', 'Headwear', 'TacticalVest', 'Backpack'].map(k => { const it = k === 'FirstPrimaryWeapon' ? pvGun(b) : pvItems(b, k); return it ? pvPic(it, 'box') : pvNone('box'); }).join('')}</div>
      <p class="pv-cn">${esc(tr(T('지금 보이는 장비가 그대로 새 세트가 됩니다. 복사한 뒤에는 세트 탭에서 고칠 수 있습니다.', 'The gear you see becomes a new set. You can edit it on the Sets tab afterwards.')))}</p>
      ${row(T('세트 이름', 'Set name'), `<input type="text" maxlength="64" data-at-in="pvname" value="${esc(c.name)}">`)}
      ${row(T('가져올 것', 'Bring along'), `<div class="pv-ck"><label class="on fix"><input type="checkbox" checked disabled>${esc(tr(T('무기·장비·부착물', 'Weapons, gear, parts')))}</label>${pick('ammo', T('탄약·탄창', 'Ammo, magazines'))}${pick('loot', T('가방·주머니 물건', 'Backpack and pocket items'))}${pick('cloth', T('옷', 'Clothing'))}</div>`)}
      ${row(T('입을 봇', 'Worn by'), `<div class="pv-seg">${who.map(([k, l]) => `<button data-at="pvwho|${k}" aria-pressed="${c.who === k}">${esc(l)}</button>`).join('')}</div>`)}
      ${full ? `<p class="pv-cn warn">${esc(tr(T('세트가 200개라 더 만들 수 없습니다. 안 쓰는 세트를 먼저 지우십시오.', 'You already have 200 sets. Delete one you do not use first.')))}</p>` : ''}`,
      btn('pvcopyx', esc(tr(T('취소', 'Cancel')))) + btn('pvcopygo|1', esc(tr(T('복사하고 세트 탭 열기', 'Copy and open Sets'))), '', full ? ' disabled' : '') + btn('pvcopygo|0', esc(tr(T('복사', 'Copy'))), 'primary', full ? ' disabled' : ''));
  }
  /** 뽑힌 봇 → AppleTree 세트. opt: {name, ammo, loot, cloth}. 아이템 번호는 새로, 자리·개수는 그대로. */
  function pvToSet(b, opt) {
    const slots = {}, MAX = 400;
    for (const [k, v] of Object.entries((b && b.slots) || {})) {
      if (!v || !Array.isArray(v.items) || !v.items.length || k === 'SecuredContainer' || k === 'Dogtag') continue;
      let l = v.items; const drop = new Set();
      for (const i of l.slice(1)) {
        const kind = i.location ? pvKind(i._tpl) : '';
        if (!opt.ammo && (PV_AMMO.test(i.slotId || '') || i.location && (kind === 'magazine' || kind === 'ammo'))) drop.add(i._id);
        else if (!opt.loot && i.location && i.parentId === l[0]._id && kind !== 'magazine' && kind !== 'ammo') drop.add(i._id);
      }
      for (const id of drop) l = dropTree(l, id);
      slots[k] = { items: reId(l.slice(0, MAX)) };
    }
    const s = { id: newId(), name: String(opt.name || '').trim().slice(0, 64) || tr(T('미리보기 세트', 'Preview set')), side: 'any', source: 'preview', slots };
    if (opt.cloth && b.clothes) { const c = {}; if (b.clothes.body) c.body = b.clothes.body; if (b.clothes.feet) c.feet = b.clothes.feet; if (Object.keys(c).length) s.clothes = c; }
    // 가방: 물건을 안 가져오면 Gravity 규칙대로, 가져오는데 이 봇 가방이 비어 있었으면 비운 채로
    if (slots.Backpack) { if (!opt.loot) s.bag = 'gravity'; else if (!slots.Backpack.items.some(i => i.location)) s.bag = 'empty'; }
    return s;
  }
  function pvCopyGo(open) {
    const p = ui.pv, c = p.copy, b = c && p.data && (p.data.bots || [])[c.i]; if (!b || !featureOn()) return;
    if (sets().length >= 200) return H.toast(tr(T('세트는 200개까지 만들 수 있습니다', 'You can keep up to 200 sets')));
    const s = pvToSet(b, c), a = edit(); a.sets.push(s); ui.sel = s.id;
    if (c.who === 'here') placeCell(s.id, p.role, String(b.tier - 1), true);
    p.copy = null; if (open || c.who === 'other') { p.sel = -1; ui.tab = 'sets'; lsSet('appletree.tab', 'sets'); if (c.who === 'other') ui.placeOpen = true; }
    H.toast(fmt(tr(T('"{n}" 세트를 만들었습니다. 위의 저장을 눌러야 게임에 적용됩니다', 'Made the set "{n}". Press Save at the top to use it in the game')), { n: s.name })); return done(s.id);
  }
  const pvOpenCopy = i => { const p = ui.pv, b = p.data && (p.data.bots || [])[i]; if (!b || b.set) return; const g = pvGun(b); p.copy = { i, name: `${roleLabel(p.role)} T${b.tier}${g ? ' ' + bname(g[0]._tpl) : ''}`.slice(0, 64), ammo: true, loot: true, cloth: true, who: 'later' }; H.rerender(); };

  function rollTab() {
    const p = ui.pv; loadClothing(); pvRoles();
    if (!p.roles) return `<section class="at-panel pv-wait"><p>${esc(tr(T('봇 목록을 불러오는 중…', 'Loading the bot list…')))}</p></section>`;
    if (typeof H.gearLocked === 'function' && H.gearLocked()) return `<section class="at-panel pv-wait"><p>${esc(tr(T('APBS가 봇 장비를 맡고 있어 미리볼 Gravity 장비가 없습니다. APBS를 빼면 다시 볼 수 있습니다.', 'APBS is handling bot gear, so there is no Gravity gear to preview. Remove APBS to use this again.')))}</p></section>`;
    if (!p.roles.length) return `<section class="at-panel pv-wait"><p>${esc(p.err || tr(T('미리볼 봇이 없습니다', 'No bots to preview')))}</p></section>`;
    const d = p.data; let out = '';
    if (d && Array.isArray(d.bots)) wantBriefs(d.bots.flatMap(b => Object.values(b.slots || {}).flatMap(v => (v.items || []).map(i => i._tpl))));
    if (p.busy) out = `<section class="at-panel pv-wait"><p>${esc(tr(T('봇을 뽑는 중…', 'Rolling bots…')))}</p></section>`;
    else if (p.err) out = `<section class="at-panel pv-wait"><p>${esc(p.err)}</p>${btn('pvroll', esc(tr(T('다시 뽑기', 'Roll again'))), 'primary')}</section>`;
    else if (d && d.off) out = `<section class="at-panel pv-wait"><p>${esc(tr(d.locked ? T('다른 모드가 봇 장비를 맡고 있어 미리볼 수 없습니다.', 'Another mod handles bot gear, so there is nothing to preview.') : T('Gravity 장비 기능이 꺼져 있습니다. 켜고 저장한 뒤 다시 뽑으십시오.', 'Gravity loadouts are off. Turn them on, save, then roll again.')))}</p></section>`;
    else if (d && !(d.bots || []).length) out = `<section class="at-panel pv-wait"><p>${esc(tr(p.kit === 'sets' ? T('고른 티어에 배치한 세트가 없습니다. 배치 탭에서 세트를 넣거나 다른 장비 방식을 고르십시오.', 'No sets are placed at these tiers. Add one on the Placement tab or pick another gear option.') : T('나온 봇이 없습니다. 다시 뽑아 보십시오.', 'No bots came out. Try rolling again.')))}</p></section>`;
    else if (d) out = pvTable();
    else out = `<section class="at-panel pv-wait"><p>${esc(tr(T('위에서 봇과 티어를 고른 뒤 뽑으십시오. 실제 레이드와 같은 방법으로 10명을 만듭니다.', 'Pick a bot and tiers above, then roll. Ten bots are made the same way a raid makes them.')))}</p>${btn('pvroll', esc(tr(T('10명 뽑기', 'Roll 10 bots'))), 'primary')}</section>`;
    const note = (pvChanged() ? `<div class="at-note warn" role="status">${esc(tr(T('저장하지 않은 수정은 미리보기에 나오지 않습니다. 저장한 뒤 다시 뽑으십시오.', 'Unsaved changes do not show here. Save, then roll again.')))}</div>` : '')
      + (d && d.gravity === false ? `<div class="at-note" role="status">${esc(tr(T('이 봇은 "Gravity 장비 적용"이 꺼져 있어 게임 기본 장비로 나옵니다. 티어를 바꿔도 같습니다.', 'Gravity gear is off for this bot, so it uses the game\'s own loadout at every tier.')))}</div>` : '');
    pvFit(); return `<div class="pv">${pvPickBox()}${note}${out}</div>${pvDialog()}${pvCopyBox()}`;
  }
  // 긴 이름은 자르지 않고 정해진 줄 수에 들어갈 때까지 글자를 줄인다(11px까지)
  let pvFitQ = 0;
  function pvFit() {
    if (pvFitQ || typeof document === 'undefined' || typeof requestAnimationFrame !== 'function') return;
    pvFitQ = requestAnimationFrame(() => { pvFitQ = 0; try {
      for (const el of document.querySelectorAll('.pv-dlg [data-fit]')) { el.style.fontSize = ''; const cs = getComputedStyle(el); let px = parseFloat(cs.fontSize); const max = +el.dataset.fit; for (let n = 0; n < 8 && px > 11; n++) { const lh = parseFloat(getComputedStyle(el).lineHeight) || px * 1.3; const rg = document.createRange(); rg.selectNodeContents(el); if (rg.getBoundingClientRect().height <= lh * max + 2 && el.scrollWidth <= el.clientWidth + 1) break; px -= .5; el.style.fontSize = px + 'px'; } }
    } catch (_) { } });
  }
  function pvAct(a, x) {
    const p = ui.pv;
    switch (a) {
      case 'pvgrp': case 'pvrole': if (x === p.role && a === 'pvrole') return; pvPick(x); return pvRoll();
      case 'pvtier': {
        const n = x === 'all' ? (p.tiers.length === 7 ? null : PV_ALL.slice()) : p.tiers.includes(+x) ? p.tiers.filter(t => t !== +x) : p.tiers.concat(+x).sort();
        if (!n || !n.length) return H.toast(tr(x === 'all' ? T('이미 모든 티어를 골랐습니다. 빼려면 티어를 누르십시오', 'All tiers are already picked. Click a tier to remove it') : T('티어는 하나 이상 골라야 합니다', 'Keep at least one tier')));
        p.tiers = n; return p.data || p.busy ? (p.busy = false, pvRoll()) : H.rerender();
      }
      case 'pvkit': if (p.kit === x) return; p.kit = x; return p.data || p.busy ? (p.busy = false, pvRoll()) : H.rerender();
      case 'pvroll': return pvRoll();
      case 'pvview': p.view = x; if (x !== 'all') p.shut[x] = false; return H.rerender();
      case 'pvshut': p.shut[x] = !p.shut[x]; return H.rerender();
      case 'pvshutall': for (const t of PV_ALL) p.shut[t] = x === '1'; return H.rerender();
      case 'pvopen': p.open[x] = !p.open[x]; return H.rerender();
      case 'pvsee': p.sel = +x; return H.rerender();
      case 'pvclose': p.sel = -1; return H.rerender();
      case 'pvstep': { const n = p.data ? (p.data.bots || []).length : 0; if (n) p.sel = (p.sel + +x + n) % n; H.rerender(); try { document.querySelectorAll('.pv-body,.pv-c').forEach(e => { e.scrollTop = 0; }); } catch (_) { } return; }
      case 'pvbig': p.big = x === '1'; lsSet('appletree.pvbig', p.big); return H.rerender();
      case 'pvfold': { const f = pvFold(); f[x] = !f[x]; lsSet('appletree.pvfold', f); return H.rerender(); }
      case 'pvjump': { const f = pvFold(); if (f[x]) { f[x] = false; lsSet('appletree.pvfold', f); H.rerender(); } try { document.getElementById('pv-fl-' + x).scrollIntoView({ block: 'start' }); } catch (_) { } return; }
      case 'pvcopy': return pvOpenCopy(+x);
      case 'pvcopyx': p.copy = null; return H.rerender();
      case 'pvwho': if (p.copy) p.copy.who = x; return H.rerender();
      case 'pvcopygo': return pvCopyGo(x === '1');
      case 'pvon': setFeature(true); done(); return;
      case 'pvback': ui.offRoll = false; return H.rerender();
      case 'pventer': ui.offRoll = true; return H.rerender();
    }
  }

  function render() {
    // 꺼져 있어도 봇 미리보기는 Gravity 장비만으로 볼 수 있다(Gravity 장비 화면의 "봇 미리보기 열기")
    if (!featureOn()) { if (!ui.offRoll) return offPage(); keepScroll(); loadCatalog(); loadPhotoSettings();
      return `<div class="at">${`<div class="at-tabrow"><div class="at-tabs"><button aria-selected="true">${esc(tr(T('봇 미리보기', 'Bot preview')))}</button></div>${btn('pvback', esc(tr(T('AppleTree 소개로', 'About AppleTree'))), 'link')}</div>`}<div class="at-tabbody">${rollTab()}</div></div>`; }
    keepScroll();
    loadCatalog(); loadPhotoSettings();
    if (!ui.tab) ui.tab = TABS.some(x => x[0] === lsGet('appletree.tab', '')) ? lsGet('appletree.tab', '') : 'sets';
    const s = cur();
    if (s && ui.sel !== s.id) ui.sel = s.id;
    let body = '';
    if (ui.tab === 'place') body = (ui.panel === 'copy' ? copyPanel() : '') + `<div class="at-placework">${placeTab()}</div>`;
    else if (ui.tab === 'stats') body = `<div class="at-sv">${btn('sv|set', esc(tr(T('세트별', 'By set'))), '', ` aria-pressed="${ui.sv === 'set'}"`)}${btn('sv|bot', esc(tr(T('봇별', 'By bot'))), '', ` aria-pressed="${ui.sv === 'bot'}"`)}</div>${statsTab()}`;
    else if (ui.tab === 'opts') body = optsTab();
    else if (ui.tab === 'roll') body = rollTab();
    else body = (ui.panel && ui.panel !== 'copy' ? panel() : '') + (s ? `<div class="at-work">${setList()}${board(s)}${inspector(s)}</div>` : `<div class="at-work one">${setList()}</div>`);
    // Gravity 첫 안내·인트로가 남아 있으면 겹치지 않게 다음에 다시 본다(닫히면 이 화면을 다시 그린다)
    if (!ui.tourChecked && !(H.tourBusy && H.tourBusy())) { ui.tourChecked = true; if (lsGet(TOUR_KEY, '') !== TOUR_VER && canTour() && !document.getElementById('gTour')) setTimeout(openTour, 500); }
    schedFx();
    return `<div class="at${ui.photo.format === 'jpg' ? ' at-jpg' : ''}">${topBox()}${tabs()}<div class="at-tabbody" role="tabpanel">${askBar()}${body}</div>${pop()}${menuHtml()}${progPop()}${undoBar()}</div>`;
  }

  /* ---------- 동작 ---------- */
  function act(a, arg, arg2, arg3) {
    if (ui.menu && a !== 'msub' && a !== 'malign') ui.menu = null;
    if (a.startsWith('pk')) return pkAct(a, arg, arg2);
    if (a.startsWith('pv')) return pvAct(a, arg);
    if (a === 'rollgo') { ui.offRoll = true; ui.tab = 'roll'; lsSet('appletree.tab', 'roll'); return H.rerender(); }
    if (a === 'bagm') { const s = curEdit(); if (!s) return; if (arg === 'set') delete s.bag; else s.bag = arg; return done(s.id); }
    if (a === 'tagon') { const at = edit(); at.tagOn = !tagOn(); return done(); }
    if (a === 'gcell' || a === 'gsel' || a === 'grot' || a === 'gdel' || a === 'gundo') return gridAct(a, arg, arg2, arg3);
    if (a === 'alt' || a === 'altadd' || a === 'altdel') return altAct(a, arg);
    if (a === 'gparts') { const s = curEdit(), v = slotVal(s, ui.slot); if (!WEAPON.has(ui.slot) || modeOf(v) !== 'fixed' || freeParts(v) === (arg === 'gravity')) return; snapshot(v); if (arg === 'gravity') v.parts = 'gravity'; else delete v.parts; return done(s.id); }
    if (a === 'sample') { const s = cur(); if (s) rollRaid(s); return H.rerender(); }
    if (a === 'raidat') { const s = cur(); if (!s) return; ui.raid = { set: s.id, at: arg + '|' + arg2 }; rollRaid(s); return H.rerender(); }
    switch (a) {
      case 'pickopen': return pickSlot(ui.slot);
      case 'tour': return openTour();
      case 'placebox': ui.placeOpen = !ui.placeOpen; if (ui.placeOpen) fx('pbox', 'open'); if (ui.placeOpen && ui.tab !== 'sets') ui.tab = 'sets'; if (ui.panel === 'sample') ui.panel = ''; return H.rerender();
      case 'pcell': { const s = cur(); if (!s) return; placeCell(s.id, arg, arg2, !effOn(s.id, arg, arg2)); return done(); }
      case 'prow': { const s = cur(); if (!s) return; return placeMany(s.id, TIER_KEYS.map(t => [arg, t])); }
      case 'pcol': { const s = cur(); if (!s) return; return placeMany(s.id, roleGroups().flatMap(g => g.ids).map(r => [r, arg])); }
      case 'pgrp': { const s = cur(), g = roleGroups()[+arg]; if (!s || !g) return; return placeMany(s.id, g.ids.flatMap(r => TIER_KEYS.map(t => [r, t]))); }
      case 'fixask': {
        const s = cur(); if (!s) return;
        if (!askOk('fixask', tr(T('자동으로 맞추시겠습니까?\n같이 못 입는 장비가 부품이면 그 부품만, 후보면 그 후보만 뺍니다\n칸끼리 부딪히면 진 쪽 칸을 Gravity로 바꿉니다(헬멧·방탄복이 먼저 남음)\n없거나 막힌 아이템도 같은 방법으로 빼고, 빈 필수 자리는 첫 후보로 채웁니다',
          'Fix this set automatically?\nFor gear that clashes, an attached part or an extra choice is removed on its own\nBetween two slots, the losing slot goes back to Gravity (helmet and body armor stay first)\nMissing or blocked items are removed the same way; empty required slots get their first option')))) return;
        const n = autoFix(s.id); H.toast(n ? fmt(tr(T('{n}곳을 고쳤습니다', 'Fixed {n} place(s)')), { n }) : tr(T('자동으로 고칠 수 없는 문제입니다 — 칸을 직접 바꾸세요', 'This cannot be fixed automatically — change the slot by hand')));
        return done(s.id);
      }
      case 'sbox': { const f = sfolds(); f[arg] = !f[arg]; if (!f[arg]) fx('sb:' + arg, 'open'); lsSet('appletree.sfold', f); return H.rerender(); }
      case 'sumfold': ui.sumOpen = !sumOpen(); if (ui.sumOpen) fx('sum', 'open'); lsSet('appletree.sum', ui.sumOpen); return H.rerender();
      case 'msub': if (ui.menu) ui.menu.sub = ui.menu.sub === arg ? '' : arg; return H.rerender();
      case 'malign': ui.align = ['left', 'center', 'right'].includes(arg) ? arg : 'left'; lsSet('appletree.align', ui.align); return H.rerender();
      case 'mren': ui.sel = arg; ui.tab = 'sets'; H.rerender(); return focusName();
      case 'mdup': ui.sel = arg; return act('dup');
      case 'mgrp': {
        const s = edit().sets.find(x => x && x.id === arg); if (!s) return H.rerender();
        if (arg2 === '::new') { ui.sel = arg; ui.newGrp = { for: arg, name: '' }; H.rerender(); return focusNewGrp(); }
        if (arg2 && arg2 !== '-') { s.group = arg2; addGroup(arg2); } else delete s.group;
        return done(s.id);
      }
      case 'mplace': ui.sel = arg; ui.tab = 'sets'; ui.placeOpen = true; return H.rerender();
      case 'mraid': ui.sel = arg; ui.tab = 'sets'; ui.panel = 'sample'; ui.raid = null; return H.rerender();
      case 'mcode': ui.sel = arg; ui.panel = 'share'; ui.code = ''; return encode('one');
      case 'mmove': return stepSet(arg, +arg2 || 1);
      case 'mdel': ui.sel = arg; return act('del');
      case 'gren': ui.newGrp = { ren: arg, name: arg }; H.rerender(); return focusNewGrp();
      case 'gnew': { const g = arg === '-' ? '' : arg; act('new'); const s = curEdit(); if (s && g) { s.group = g; done(s.id); } return; }
      case 'gcode': ui.panel = 'share'; ui.code = ''; return encode('group', arg);
      case 'gmove': return stepGroup(arg, +arg2 || 1);
      case 'kindpick': return pickKind(arg);
      case 'kindx': return toggleKind(arg, arg2);
      case 'mradd': {
        const s = curEdit(); if (!s) return; const v = slotVal(s, arg), o = v && modeOf(v) === 'fixed' ? ui.opts[v.items[0]._tpl] : null;
        if (!o || !o.mags.length) return H.toast(tr(T('이 총에 맞는 탄창을 찾지 못했습니다', 'No magazines found for this gun')));
        s.contents = s.contents && typeof s.contents === 'object' ? s.contents : { ammo: {}, mags: {}, meds: [], grenades: [] };
        const mr = (s.contents.magRows = s.contents.magRows || {}), list = (mr[arg] = mr[arg] || []);
        if (list.length >= 6) return H.toast(tr(T('탄창 줄은 무기마다 6줄까지', 'Up to 6 magazine rows per gun')));
        list.push({ mag: v.mag || (s.contents.mags || {})[arg] || o.mags[0], n: 2, ammo: v.ammo || (s.contents.ammo || {})[arg] || o.ammo[0] || '' });
        return relayoutMags(s.id, arg);
      }
      case 'mrdel': { const s = curEdit(), list = s && s.contents && s.contents.magRows && s.contents.magRows[arg]; if (!list) return; list.splice(+arg2, 1); return relayoutMags(s.id, arg); }
      case 'att': return pickAtt(arg, arg2);
      case 'attfill': { const s = curEdit(), v = slotVal(s, ui.slot); if (!v || !Array.isArray(v.items)) return; for (const it of v.items.slice()) fillRequired(s.id, ui.slot, it._id); return; }
      case 'attx': return removePart(ui.slot, arg);
      case 'minix': return removePart(arg, arg2);
      case 'minixno': return H.toast(tr(NO_X[arg] || NO_X.req));
      case 'undox': return closeUndo();
      case 'altfrom': selSlot(arg || ui.slot, true); return pickAltFrom(ui.slot);
      case 'loottable': { const s = cur(), u = s ? usesOf(s.id)[0] : null; if (H.openTable) H.openTable(u ? u.r : ui.role, u && u.t !== 'any' ? +u.t : null, 'gen'); return; }
      case 'feature': setFeature(arg === 'on'); ui.tab = arg === 'on' ? 'sets' : ui.tab; return done();
      case 'on': { const x = edit(); x.on = !x.on; return done(); }
      case 'clashok': { const x = edit(); x.allowClash = !x.allowClash; for (const s of x.sets) if (s && s.id) queueCheck(s.id); return done(); }
      case 'sel': ui.sel = arg; return H.rerender();
      case 'slot': selSlot(arg); return H.rerender();
      case 'matt': {
        selSlot(arg, true); H.rerender();
        const v = slotVal(cur(), arg), par = v && Array.isArray(v.items) && v.items.find(t => t._id === arg2); if (!par) return;
        return Promise.resolve(loadSlots(par._tpl)).then(() => wait(() => ui.slotInfo[par._tpl] && !ui.slotInfo[par._tpl].loading)).then(() => { if (ui.slot === arg) pickAtt(arg2, arg3); });
      }
      case 'slotpick': selSlot(arg); H.rerender(); return arg === 'Pockets' ? undefined : pickSlot(ui.slot);
      case 'minside': selSlot(arg, true); ui.gsel = arg2; return H.rerender();
      case 'attf': { ui.attFold = ui.attFold || new Set(); if (ui.attFold.has(arg)) ui.attFold.delete(arg); else ui.attFold.add(arg); return H.rerender(); }
      case 'attsoft': ui.softAtt = !ui.softAtt; return H.rerender();
      case 'armsoft': ui.softTab = !ui.softTab; return H.rerender();
      case 'attall': ui.attFold = new Set(arg === '0' ? ui.attParents || [] : []); return H.rerender();
      case 'gbig': ui.gbig = !gBig(); lsSet('appletree.gbig', ui.gbig); return H.rerender();
      case 'blx': { const e = curEdit(); if (!e) return; e.allowBlocked = (e.allowBlocked || []).filter(t => t !== arg); if (!e.allowBlocked.length) delete e.allowBlocked; return done(e.id); }
      case 'panel': ui.panel = arg || ''; ui.code = ''; if (arg === 'packs') ui.packs = null; return H.rerender();
      case 'packon': return packOn(arg);
      case 'packoff': return packOff(arg);
      case 'cpgo': return copyPlace();
      case 'new': { const x = edit(); if (x.sets.length >= 200) return H.toast(tr(T('세트는 200개까지', 'Up to 200 sets'))); const id = newId(); x.sets.push({ id, name: tr(T('새 세트', 'New set')) + ' ' + (x.sets.length + 1), side: 'any', slots: {} }); ui.sel = id; return done(id); }
      case 'dup': { const s = curEdit(); if (!s) return; const x = edit(); const c = JSON.parse(JSON.stringify(s)); c.id = newId(); c.name = sName(s) + ' ' + tr(T('복사본', 'copy')); delete c.source; x.sets.push(c); ui.sel = c.id; return done(c.id); }
      case 'del': {
        const s = curEdit(); if (!s) return;
        if (!askOk('del', fmt(tr(T('세트 "{n}"을(를) 지울까요? 배치에서도 빠집니다.', 'Delete set "{n}"? It is also removed from placement.')), { n: sName(s) }))) return;
        const x = edit(); x.sets = x.sets.filter(y => y !== s);
        for (const r of Object.values(x.place)) for (const t of Object.values(r || {})) if (t && Array.isArray(t.sets)) t.sets = t.sets.filter(e => e.id !== s.id);
        ui.sel = x.sets[0] ? x.sets[0].id : null; delete ui.checks[s.id]; return done();
      }
      case 'mode': {
        const s = curEdit(); if (!s) return; s.slots = s.slots || {}; snapshot(s.slots[ui.slot]);
        if (arg === 'empty') s.slots[ui.slot] = 'empty';
        else if (arg === 'gravity') delete s.slots[ui.slot];
        else if (modeOf(s.slots[ui.slot]) !== 'fixed') { delete s.slots[ui.slot]; ui.q = ''; if (WEAPON.has(ui.slot)) { ui.panel = 'import'; } }
        return done(s.id);
      }
      case 'pick': return setSlot(ui.slot, arg);
      case 'tab': ui.tab = arg; lsSet('appletree.tab', arg); ui.pk = null; ui.panel = ''; ui.ask = null; ui.newGrp = null; return H.rerender();
      case 'fold': ui.fold[arg] = !ui.fold[arg]; if (!ui.fold[arg]) fx('grp:' + arg, 'open'); lsSet('appletree.fold', ui.fold); return H.rerender();
      case 'adds': ui.addsOpen = !ui.addsOpen; if (ui.addsOpen) fx('adds', 'open'); return H.rerender();
      case 'tip': ui.tipOpen = !ui.tipOpen; return H.rerender();
      case 'sv': ui.sv = arg === 'bot' ? 'bot' : 'set'; return H.rerender();
      case 'role': ui.role = arg; ui.cp = { r: {}, t: {} }; return H.rerender();
      // 새 그룹: 페이지 안 입력칸(앱 안 브라우저는 prompt()가 없음 — 12-14). for = 만든 뒤 넣을 세트 id
      case 'newgrp': ui.newGrp = { for: '', name: '' }; H.rerender(); return focusNewGrp();
      case 'ngok': return makeGroup();
      case 'ngcancel': ui.newGrp = null; return H.rerender();
      case 'askno': ui.ask = null; return H.rerender();
      case 'askyes': { const q = ui.ask; ui.ask = null; if (!q) return H.rerender(); ui.askOk = q.key; const p = q.key.split('|'); try { return act(p[0], p[1], p[2], p[3]); } finally { ui.askOk = null; } }
      case 'grpdel': {
        if (!askOk('grpdel|' + arg, fmt(tr(T('그룹 "{n}"을(를) 지울까요? 세트는 지우지 않고 "그룹 없음"으로 옮깁니다.', 'Delete group "{n}"? Its sets stay and move to "No group".')), { n: arg }))) return;
        const x = edit(); x.groups = (Array.isArray(x.groups) ? x.groups : []).filter(g => g !== arg);
        for (const s of x.sets) if (s && s.group === arg) delete s.group;
        if (ui.sf.group === arg) ui.sf.group = '';
        return done();
      }
      case 'own': { const p = placeEditAt(ui.role, arg), src = placeOf(ui.role, 'any'); if (src && !(p.sets || []).length && !+p.share) { p.share = +src.share || 0; p.sets = JSON.parse(JSON.stringify((src.sets || []).filter(e => e && e.id))); } return done(); }
      case 'unown': { const x = edit(), r = x.place[ui.role]; if (r) { delete r[arg]; if (!Object.keys(r).length) delete x.place[ui.role]; } return done(); }
      case 'padd': return addToRow(arg);
      case 'punuse': { const p = placeEditAt(ui.role, arg); p.sets = (p.sets || []).filter(e => e && e.id !== arg2); return done(); }
      case 'cloth': return pickCloth(arg);
      case 'preload': return preloadAll();
      case 'contents': {
        const s = curEdit(); if (!s) return;
        if (arg === 'auto') { delete s.contents; for (const k of WEAPON) { const v = slotVal(s, k); if (modeOf(v) === 'fixed') for (const o of [v].concat(v.alt || [])) { delete o.ammo; delete o.mag; } } } else if (!s.contents) s.contents = { ammo: {}, mags: {}, meds: [], grenades: [] };
        return done(s.id);
      }
      case 'imp': return importBuild(arg, arg2);
      case 'myclothes': return myClothes();
      case 'encode': return encode(arg, arg2);
      case 'copy': try { navigator.clipboard.writeText(ui.code); H.toast(tr(T('복사했습니다', 'Copied'))); } catch (_) { H.toast(tr(T('복사하지 못했습니다 — 직접 선택해 복사하세요', 'Could not copy — select and copy it yourself'))); } return;
      case 'decode': return decode();
      case 'photo': return photoAct(arg, arg2);
    }
  }
  async function importBuild(id, slot) {
    const r = await api('import', slot ? { profile: ui.profile, build: id, slot } : { profile: ui.profile, build: id });
    if (!r || r.error || !r.set) return H.toast(tr(T('가져오지 못했습니다: ', 'Import failed: ')) + ((r && r.error) || ''));
    const s = cur();
    // 무기 빌드는 고른 세트의 그 칸에 넣는다(세트가 없으면 새 세트)
    if (slot && s) { const e = curEdit(); e.slots = e.slots || {}; e.slots[slot] = r.set.slots[slot]; ui.slot = slot; H.toast(tr(T('무기를 넣었습니다', 'Weapon added'))); return done(e.id); }
    addSets([r.set]);
  }
  async function myClothes() {
    const r = await apiQuiet('clothes?profile=' + encodeURIComponent(ui.profile));
    const s = curEdit(); if (!s || !r || r.error) return H.toast(tr(T('옷을 읽지 못했습니다', 'Could not read clothing')));
    s.clothes = { body: r.clothes.body || undefined, feet: r.clothes.feet || undefined }; return done(s.id);
  }
  async function encode(which, grp) {
    const g = grp || (cur() && cur().group);
    const list = which === 'all' ? sets() : which === 'group' && g ? setsIn(g) : [cur()].filter(Boolean);
    const r = await api('code/encode', { sets: list });
    if (!r || r.error) return H.toast((r && r.error) || 'error');
    ui.code = r.code; H.rerender();
  }
  async function decode() {
    const r = await api('code/decode', { code: ui.paste });
    if (!r || r.error) return H.toast((r && r.error) || 'error');
    const have = new Set(sets().map(s => s.id));
    // 받은 세트는 새 id로(내 세트를 덮지 않게)
    addSets((r.sets || []).map(s => (have.has(s.id) ? Object.assign({}, s, { id: newId() }) : s)));
    ui.paste = ''; ui.panel = '';
  }
  function input(key, el, commit) {
    const [k, arg, arg2] = String(key).split('|');
    const v = el.value;
    switch (k) {
      case 'clearoff': ui.photo.clearOff = !!el.checked; return;
      case 'pkf': {
        ui.pkf[arg] = arg === 'q' ? String(v) : v === '' ? '' : Math.max(0, +v || 0); ui.pkf.page = 1;
        // 찾기 칸은 치는 동안에도 거른다(0.25초 묶음). 치는 칸은 Gravity의 다시 그리기(swapHtml)가 그대로 둔다
        if (commit) return H.rerender();
        if (arg !== 'q') return;
        clearTimeout(timers.pkq); timers.pkq = setTimeout(() => H.rerender(), 250);
        return;
      }
      case 'role': if (commit) { ui.role = v; H.rerender(); } return;
      case 'pvname': if (ui.pv.copy) ui.pv.copy.name = String(v).slice(0, 64); return;
      case 'pvcp': if (ui.pv.copy && ['ammo', 'loot', 'cloth'].includes(arg) && commit) { ui.pv.copy[arg] = !!el.checked; H.rerender(); } return;
      case 'cpr': case 'cpt': ui.cp[k === 'cpr' ? 'r' : 't'][arg] = !!el.checked; return;
      case 'q': ui.q = v; clearTimeout(timers.q); if (commit) H.rerender(); else timers.q = setTimeout(() => H.rerender(), 250); return;
      case 'profile': ui.profile = v; if (commit) H.rerender(); return;
      case 'paste': ui.paste = v; return;
      case 'ngname': if (ui.newGrp) ui.newGrp.name = String(v); return;
      case 'sf': ui.sf[arg] = String(v); if (commit || arg !== 'q') return H.rerender();
        clearTimeout(timers.sfq); timers.sfq = setTimeout(() => H.rerender(), 250);
        return;
      case 'share': {
        const n = Math.max(0, Math.min(100, Math.round(+v || 0))), t = arg || 'any';
        if (!commit) { try { const b = document.querySelector(`[data-at-share="${t}"]`); if (b) b.textContent = n + '%'; } catch (_) { } return; }
        placeEditAt(ui.role, t).share = n; return done();
      }
      // 한 번에 조정: 이미 있는 줄(모든 티어 + 따로 정한 티어)에만 — 따르는 줄을 새로 만들지 않고, 세트가 없는 줄에 넣지 않는다
      case 'allshare': case 'allpw': {
        const n = Math.max(0, Math.min(100, Math.round(+v || 0))), key = k === 'allshare' ? k : k + '|' + arg;
        if (!commit) { try { const b = document.querySelector(`[data-at-all="${key}"]`); if (b) b.textContent = n + (k === 'allshare' ? '%' : ''); } catch (_) { } return; }
        for (const t of TIER_KEYS) {
          if (!placeOf(ui.role, t)) continue;
          const p = placeEditAt(ui.role, t);
          if (k === 'allshare') p.share = n; else { const e = (p.sets || []).find(x => x && x.id === arg); if (e) e.w = n; }
        }
        return done();
      }
      // 세트 값: 0~100, 다른 세트를 깎지 않는다. 움직이는 동안은 숫자만 바꾸고 놓을 때 저장
      case 'pw': case 'altw': {
        const n = Math.max(0, Math.min(100, Math.round(+v || 0)));
        if (!commit) { try { const b = document.querySelector(`[data-at-pct="${k}|${arg}${arg2 != null ? '|' + arg2 : ''}"]`); if (b) b.textContent = n; } catch (_) { } return; }
        if (k === 'pw') { const p = placeEditAt(ui.role, arg), e = (p.sets || []).find(x => x && x.id === arg2); if (!e) return; e.w = n; return done(); }
        const se = curEdit(), ve = slotVal(se, ui.slot); if (!ve || !Array.isArray(ve.alt)) return;
        const x = [ve].concat(ve.alt)[+arg]; if (!x) return; snapshot(ve); x.w = n; return done(se.id);
      }
      case 'group': {
        if (!commit) return; const s = curEdit(); if (!s) return;
        let g = String(v);
        if (g === '\u0001new') { ui.newGrp = { for: s.id, name: '' }; H.rerender(); return focusNewGrp(); }
        if (g) s.group = g.slice(0, 24); else delete s.group;
        return done(s.id);
      }
    }
    if (!commit) return;
    const s = curEdit(); if (!s) return;
    if (k === 'mrmag' || k === 'mrn' || k === 'mrammo') {
      const row = (((s.contents || {}).magRows || {})[arg] || [])[+arg2]; if (!row) return;
      if (k === 'mrn') row.n = Math.max(0, Math.min(10, Math.round(+v || 0))); else row[k === 'mrmag' ? 'mag' : 'ammo'] = String(v);
      return relayoutMags(s.id, arg);
    }
    if (k === 'altname') { const ve = slotVal(s, ui.slot), n = String(v).trim().slice(0, 40); if (modeOf(ve) !== 'fixed' || n === (ve.name || '')) return; snapshot(ve); if (n) ve.name = n; else delete ve.name; }
    else if (k === 'name') s.name = String(v).slice(0, 64) || s.id;
    else if (k === 'side') s.side = ['usec', 'bear'].includes(v) ? v : 'any';
    else if (k === 'body' || k === 'feet') { s.clothes = s.clothes || {}; if (v) s.clothes[k] = v; else delete s.clothes[k]; }
    else if ((k === 'ammo' || k === 'mag') && modeOf(slotVal(s, arg)) === 'fixed' && slotVal(s, arg)[k] != null) slotVal(s, arg)[k] = String(v);
    else if (k === 'ammo' || k === 'mag') { s.contents = s.contents || { ammo: {}, mags: {}, meds: [], grenades: [] }; const m = k === 'ammo' ? (s.contents.ammo = s.contents.ammo || {}) : (s.contents.mags = s.contents.mags || {}); if (v) m[arg] = v; else delete m[arg]; }
    else if (k === 'med' || k === 'nade') {
      s.contents = s.contents || { ammo: {}, mags: {}, meds: [], grenades: [] };
      const f = k === 'med' ? 'meds' : 'grenades', l = Array.isArray(s.contents[f]) ? s.contents[f] : (s.contents[f] = []);
      const i = l.findIndex(x => x && x.tpl === arg);
      if (el.checked && i < 0) l.push({ tpl: arg, w: 1 }); else if (!el.checked && i >= 0) l.splice(i, 1);
    } else return;
    done(s.id);
  }

  // 클릭·입력은 문서에 한 번만 붙이는 위임 처리기
  document.addEventListener('click', e => {
    const t = e.target; if (!t || !t.closest) return;
    const b = t.closest('[data-at]') || t.closest('button');
    // 메뉴 밖 빈 곳을 누르면 닫기(동작 버튼이면 act가 닫음)
    if (ui.menu && !t.closest('.at-menu') && !(b && b.dataset && b.dataset.at)) { ui.menu = null; return H.rerender(); }
    if (!b || !b.dataset || !b.dataset.at) return;
    const [a, x, y, z] = b.dataset.at.split('|');
    try { act(a, x, y, z); } catch (err) { try { console.warn('appletree', err); } catch (_) { } }
  });
  const onInput = commit => e => { const el = e.target; if (!el || !el.dataset || el.dataset.atIn == null) return; try { input(el.dataset.atIn, el, commit); } catch (err) { try { console.warn('appletree', err); } catch (_) { } } };
  document.addEventListener('input', onInput(false));
  document.addEventListener('change', onInput(true));
  document.addEventListener('keydown', e => {
    if (!e || !isOpen()) return;
    const tag = e.target && e.target.tagName ? String(e.target.tagName).toUpperCase() : '';
    if (ui.pk) {
      if (e.key === 'Escape') return closePicker();
      try { pkKeys(e, tag); } catch (_) { }
      return;
    }
    if (ui.menu) {
      if (e.key === 'Escape') { ui.menu = null; return H.rerender(); }
      if (/^Arrow(Up|Down)$/.test(e.key)) { const l = [...document.querySelectorAll('.at-menu button')], i = l.indexOf(document.activeElement); if (l.length) { if (e.preventDefault) e.preventDefault(); l[(i + (e.key === 'ArrowDown' ? 1 : -1) + l.length) % l.length].focus(); } return; }
    }
    if (ui.newGrp && e.target && e.target.dataset && e.target.dataset.atIn === 'ngname') {
      if (e.key === 'Enter') { if (e.preventDefault) e.preventDefault(); try { makeGroup(); } catch (err) { try { console.warn('appletree', err); } catch (_) { } } }
      else if (e.key === 'Escape') { ui.newGrp = null; H.rerender(); }
      return;
    }
    if (e.key === 'Escape' && (ui.pv.copy || ui.pv.sel >= 0) && (ui.tab === 'roll' || !featureOn())) { if (ui.pv.copy) ui.pv.copy = null; else ui.pv.sel = -1; return H.rerender(); }
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    if (ui.pv.sel >= 0 && !ui.pv.copy && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) { if (e.preventDefault) e.preventDefault(); return pvAct('pvstep', e.key === 'ArrowLeft' ? '-1' : '1'); }
    try {
      // 작은 사진에 초점을 두고 Delete = 옆의 X
      const mw = e.key === 'Delete' && e.target && e.target.closest ? e.target.closest('.at-mw') : null, mx = mw && mw.querySelector('.at-mini-x');
      if (mx && mx.dataset.at) { if (e.preventDefault) e.preventDefault(); const [xa, x1, x2] = mx.dataset.at.split('|'); return act(xa, x1, x2); }
      if ((e.ctrlKey || e.metaKey) && String(e.key).toLowerCase() === 'z' && ui.undo.length) { if (e.preventDefault) e.preventDefault(); gridAct('gundo'); }
      else if (ui.gsel && (e.key === 'r' || e.key === 'R')) gridAct('grot');
      else if (ui.gsel && e.key === 'Delete') gridAct('gdel');
      else if (ui.gsel && e.key === 'Escape') { ui.gsel = null; H.rerender(); }
    } catch (err) { try { console.warn('appletree', err); } catch (_) { } }
  });
  // 세트·그룹 우클릭 메뉴(키보드 메뉴 키도 같은 이벤트)
  document.addEventListener('contextmenu', e => {
    if (!isOpen()) return; const t = e.target, row = t && t.closest && (t.closest('[data-atset]') || t.closest('[data-atgrp]'));
    if (!row) { if (ui.menu) { ui.menu = null; H.rerender(); } return; }
    if (e.preventDefault) e.preventDefault();
    let x = e.clientX, y = e.clientY; if (!x && !y && row.getBoundingClientRect) { const r = row.getBoundingClientRect(); x = r.left + 24; y = r.bottom; }
    try { if (row.dataset.atset) openMenu('set', row.dataset.atset, x, y); else openMenu('grp', row.dataset.atgrp, x, y); } catch (err) { try { console.warn('appletree', err); } catch (_) { } }
  });
  // 세트 끌어 옮기기(3차 후기 1번): 세트 위 = 그 앞·뒤로(그 세트의 그룹으로), 그룹 머리 = 그 그룹 끝으로
  const dropAt = e => { const t = e.target; return t && t.closest ? t.closest('[data-atset]') || t.closest('[data-atgrp]') : null; };
  const clearDrop = () => { try { document.querySelectorAll('.at-drop-b,.at-drop-a,.at-drop-g,.at-over').forEach(n => n.classList.remove('at-drop-b', 'at-drop-a', 'at-drop-g', 'at-over')); } catch (_) { } };
  document.addEventListener('dragstart', e => { const li = e.target && e.target.closest && e.target.closest('[data-atset]'); if (!li || !isOpen()) return; ui.drag = li.dataset.atset; try { e.dataTransfer.setData('text/plain', ui.drag); e.dataTransfer.effectAllowed = 'copyMove'; } catch (_) { } li.classList.add('at-dragging'); markSlots(); });
  // 놓을 수 있는 장비 칸 표시. 끄는 동안 화면이 다시 그려져도 slotCell이 같은 표시를 붙인다.
  const slotAt = e => { const t = e.target; return t && t.closest ? t.closest('[data-atslot]') : null; };
  function markSlots() { try { document.querySelectorAll('[data-atslot]').forEach(n => { const c = dropCls(n.dataset.atslot); n.classList.toggle('at-can', c === ' at-can'); n.classList.toggle('at-cant', c === ' at-cant'); }); } catch (_) { } }
  // 끄는 중에 목록이 다시 그려지면 dragend가 문서까지 안 올라온다 → 단추를 뗀 마우스가 움직이면 끝난 것으로 본다
  document.addEventListener('mousemove', e => { if (ui.drag && !e.buttons) { ui.drag = null; clearDrop(); markSlots(); } });
  document.addEventListener('dragover', e => { const c = ui.drag && slotAt(e); if (!c || !canDrop(c.dataset.atslot)) return; if (e.preventDefault) e.preventDefault(); try { e.dataTransfer.dropEffect = 'copy'; } catch (_) { } clearDrop(); c.classList.add('at-over'); });
  document.addEventListener('drop', e => { const c = ui.drag && isOpen() && slotAt(e); if (!c || !canDrop(c.dataset.atslot)) return; if (e.preventDefault) e.preventDefault(); const id = ui.drag; ui.drag = null; clearDrop(); markSlots(); try { altDrop(c.dataset.atslot, id); } catch (err) { try { console.warn('appletree', err); } catch (_) { } } });
  document.addEventListener('dragover', e => {
    if (!ui.drag) return; const d = dropAt(e); if (!d) return; if (e.preventDefault) e.preventDefault();
    clearDrop(); if (d.dataset.atgrp != null) d.classList.add('at-drop-g'); else { const r = d.getBoundingClientRect(); d.classList.add(e.clientY > r.top + r.height / 2 ? 'at-drop-a' : 'at-drop-b'); }
  });
  document.addEventListener('drop', e => {
    if (!ui.drag || !isOpen()) return; const d = dropAt(e); if (!d) return; if (e.preventDefault) e.preventDefault();
    const id = ui.drag; ui.drag = null; clearDrop(); fx('set:' + id, 'flash');
    try { if (d.dataset.atgrp != null) moveSet(id, null, false, d.dataset.atgrp === '-' ? '' : d.dataset.atgrp); else { const r = d.getBoundingClientRect(); moveSet(id, d.dataset.atset, e.clientY > r.top + r.height / 2); } } catch (err) { try { console.warn('appletree', err); } catch (_) { } }
  });
  document.addEventListener('dragend', () => { if (!ui.drag) return; ui.drag = null; clearDrop(); markSlots(); try { document.querySelectorAll('.at-dragging').forEach(n => n.classList.remove('at-dragging')); } catch (_) { } });
  // 격자 끌어 놓기: 물건을 끌면 고른 것으로, 칸에 놓으면 그 칸 누르기와 같음
  document.addEventListener('dragstart', e => { const b = e.target && e.target.closest && e.target.closest('[data-at^="gsel|"]'); if (!b || !isOpen()) return; ui.gsel = b.dataset.at.split('|')[1]; try { e.dataTransfer.setData('text/plain', ui.gsel); } catch (_) { } });
  document.addEventListener('dragover', e => { const c = e.target && e.target.closest && e.target.closest('[data-at^="gcell|"]'); if (c && ui.gsel && e.preventDefault) e.preventDefault(); });
  document.addEventListener('drop', e => { const c = e.target && e.target.closest && e.target.closest('[data-at^="gcell|"]'); if (!c || !ui.gsel || !isOpen()) return; if (e.preventDefault) e.preventDefault(); const [, g, x, y] = c.dataset.at.split('|'); try { gridAct('gcell', g, x, y); } catch (_) { } });

  // 게임 안 창의 '웹에서 자세히 보기': /gravity/?atset=<세트>#appletree → 그 세트를 골라 세트 탭으로. 주소에서는 바로 지워 새로 고쳐도 다시 튀지 않게.
  try {
    const u = new URL(location.href), want = u.searchParams.get('atset');
    if (want) { ui.sel = want; ui.tab = 'sets'; lsSet('appletree.tab', 'sets'); u.searchParams.delete('atset'); history.replaceState(null, '', u.pathname + u.search + u.hash); }
  } catch (_) { }
  H.addTab({
    id: 'appletree', icon: '❦', title: T('AppleTree', 'AppleTree'),
    desc: T('사람이 맞춘 장비 세트를 봇에게 입힙니다. 세트를 입지 않는 봇은 봇별 장비 표대로 조립됩니다.', 'Dress bots in hand-made gear sets. Bots that do not wear a set are built from the per-bot gear tables.'),
    render,
  });
})();
