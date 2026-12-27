/* Gravity — 빌드 없는 소개 페이지. 언어 전환(?lang=en, 저장), 사진 탭, 나타나기 효과. */
(() => {
  'use strict';
  const root = document.documentElement;
  const key = 'gravity-site-language';
  const ok = v => v === 'ko' || v === 'en';
  const copy = {
    ko: { title: 'Gravity — SPT 봇 스폰·장비 관리', description: 'SPT 5.0 레이드에 누가, 언제, 어디서, 무엇을 들고 나오는지 웹 화면 한 곳에서 정합니다. 스폰 모듈과 장비 모듈, 설치 방법과 주의할 점을 확인합니다.' },
    en: { title: 'Gravity — Bot spawns & loadouts for SPT', description: 'Decide who shows up in your SPT 5.0 raids, when, where, and with what gear, all from one web page. See the spawn and loadout modules, how to install, and what to know first.' }
  };

  let lang = new URLSearchParams(location.search).get('lang');
  if (!ok(lang)) {
    try { const s = localStorage.getItem(key); if (ok(s)) lang = s; } catch { /* 저장소를 못 쓰는 환경 */ }
  }
  if (!ok(lang)) lang = (navigator.languages?.[0] || navigator.language || 'en').toLowerCase().startsWith('ko') ? 'ko' : 'en';
  root.lang = lang; root.dataset.lang = lang; document.title = copy[lang].title;

  function setLang(next, remember) {
    if (!ok(next)) return;
    lang = next; root.lang = next; root.dataset.lang = next; document.title = copy[next].title;
    for (const s of ['meta[name="description"]', 'meta[property="og:description"]', 'meta[name="twitter:description"]'])
      document.querySelector(s)?.setAttribute('content', copy[next].description);
    for (const s of ['meta[property="og:title"]', 'meta[name="twitter:title"]'])
      document.querySelector(s)?.setAttribute('content', copy[next].title);
    document.querySelectorAll(`[data-alt-${next}]`).forEach(el => el.setAttribute('alt', el.getAttribute(`data-alt-${next}`)));
    document.querySelectorAll(`[data-label-${next}]`).forEach(el => el.setAttribute('aria-label', el.getAttribute(`data-label-${next}`)));
    // 사진은 언어마다 다른 파일(웹 화면 한/영)
    document.querySelectorAll('img[data-src-ko]').forEach(img => {
      const src = img.getAttribute(`data-src-${next}`);
      if (src && img.getAttribute('src') !== src) img.setAttribute('src', src);
    });
    document.querySelectorAll('a[data-href-ko]').forEach(a => a.setAttribute('href', a.getAttribute(`data-href-${next}`)));
    document.querySelectorAll(`[data-ph-${next}]`).forEach(el => el.setAttribute('placeholder', el.getAttribute(`data-ph-${next}`)));
    filterFaq();
    document.querySelectorAll('[data-language]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.language === next)));
    if (remember) { try { localStorage.setItem(key, next); } catch { /* 저장 없이도 동작 */ } }
  }

  /*FAQ_HASH_START*/
  // #faq-<id> 주소로 들어오거나 링크를 누르면 그 질문을 펼친다(1.0.7: ISB 링크가 닫힌 질문으로만 가던 것)
  function openFaqFromHash() {
    const id = decodeURIComponent((location.hash || '').slice(1));
    if (!id.startsWith('faq-')) return;
    const d = document.getElementById(id);
    if (!d || d.tagName !== 'DETAILS') return;
    d.open = true;
    d.scrollIntoView({ block: 'start' });
  }
  addEventListener('hashchange', openFaqFromHash);
  /*FAQ_HASH_END*/

  // 1.2.0: FAQ 검색 — 지금 언어의 질문·답에서 찾고 맞는 질문만 남긴다(3개 이하면 펼침). 빈 묶음 제목은 숨긴다.
  function filterFaq() {
    const q = document.getElementById('faqQ'); if (!q) return;
    const words = q.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
    const items = [...document.querySelectorAll('.faq details')];
    let shown = 0;
    for (const d of items) {
      const txt = [...d.querySelectorAll('.' + lang)].map(n => n.textContent).join(' ').toLowerCase();
      const hit = words.every(w => txt.includes(w));
      d.hidden = !hit;
      if (hit) shown++;
      if (words.length && hit) { d.open = shown <= 3; d.dataset.searchOpened = '1'; }
      else if (d.dataset.searchOpened) { d.open = false; delete d.dataset.searchOpened; }
    }
    document.querySelectorAll('.faq .faq-group').forEach(h => {
      let n = h.nextElementSibling, any = false;
      while (n && !n.classList.contains('faq-group')) { if (n.tagName === 'DETAILS' && !n.hidden) any = true; n = n.nextElementSibling; }
      h.hidden = !any;
    });
    const c = document.getElementById('faqCount');
    if (c) c.textContent = words.length ? (lang === 'ko' ? `${shown} / ${items.length}개` : `${shown} of ${items.length}`) : (lang === 'ko' ? `질문 ${items.length}개` : `${items.length} questions`);
    const empty = document.getElementById('faqEmpty'); if (empty) empty.hidden = !(words.length && !shown);
  }

  // 1.3.0: AppleTree 움직이는 화면 — 멈추기 단추, '움직임 줄이기'면 처음부터 멈춘 화면(appletree-still-*)
  // 2.0.6: 움직이는 화면이 셋이 되어 그림마다 따로 멈춘다. 멈춘 그림 이름은 <이름>-still-<언어>
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  function setDemo(fig, still) {
    const img = fig.querySelector('img'), b = fig.querySelector('.demo-toggle'); if (!img || !b) return;
    for (const l of ['ko', 'en']) img.setAttribute(`data-src-${l}`, img.getAttribute(`data-src-${l}`).replace(/\/([a-z]+)-(?:still-)?(ko|en)\./, still ? '/$1-still-$2.' : '/$1-$2.'));
    img.setAttribute('src', img.getAttribute(`data-src-${lang}`));
    b.setAttribute('aria-pressed', String(still));
    b.querySelector('.ko').textContent = still ? '재생' : '멈추기'; b.querySelector('.en').textContent = still ? 'Play' : 'Pause';
  }

  function init() {
    document.querySelectorAll('.shot-frame.demo').forEach(fig => {
      fig.querySelector('.demo-toggle')?.addEventListener('click', e => setDemo(fig, e.currentTarget.getAttribute('aria-pressed') !== 'true'));
      if (calm) setDemo(fig, true);
    });
    document.querySelectorAll('[data-language]').forEach(b => b.addEventListener('click', () => setLang(b.dataset.language, true)));
    setLang(lang);

    // 화면 사진 탭
    const tabs = [...document.querySelectorAll('.shot-tab')];
    const panels = [...document.querySelectorAll('[data-shot]')];
    const pick = id => {
      tabs.forEach(t => t.setAttribute('aria-selected', String(t.dataset.target === id)));
      panels.forEach(p => { p.hidden = p.dataset.shot !== id; });
    };
    tabs.forEach(t => t.addEventListener('click', () => pick(t.dataset.target)));
    tabs.forEach((t, i) => t.addEventListener('keydown', e => {
      if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
      const n = tabs[(i + (e.key === 'ArrowRight' ? 1 : tabs.length - 1)) % tabs.length];
      n.focus(); pick(n.dataset.target);
    }));
    if (tabs[0]) pick(tabs[0].dataset.target);
    openFaqFromHash();
    const fq = document.getElementById('faqQ');
    if (fq) {
      fq.addEventListener('input', filterFaq);
      fq.addEventListener('keydown', e => { if (e.key === 'Escape') { fq.value = ''; filterFaq(); } });
      filterFaq();
    }

    // 스크롤 진행 막대·나타나기·현재 구역
    const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
    const bar = document.createElement('div'); bar.className = 'progress'; document.body.append(bar);
    const onScroll = () => {
      const h = document.documentElement.scrollHeight - innerHeight;
      bar.style.setProperty('--p', h > 0 ? scrollY / h : 0);
      root.classList.toggle('scrolled', scrollY > 10);
    };
    addEventListener('scroll', onScroll, { passive: true }); onScroll();
    if (!reduced && 'IntersectionObserver' in window) {
      const items = document.querySelectorAll('.card, .section-heading, .shot-frame, .step, .notice, .stat, .credit, .feature-row .copy, .flow li, .faq details');
      items.forEach((el, i) => { el.classList.add('rv'); el.style.setProperty('--d', (i % 4) * 0.06 + 's'); });
      const io = new IntersectionObserver(es => es.forEach(e => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: 0.08 });
      items.forEach(el => io.observe(el));
    }
    const links = [...document.querySelectorAll('.main-nav a')];
    const spy = new IntersectionObserver(es => es.forEach(e => {
      if (e.isIntersecting) links.forEach(a => a.classList.toggle('is-here', a.getAttribute('href') === '#' + e.target.id));
    }), { rootMargin: '-45% 0px -50% 0px' });
    document.querySelectorAll('main section[id]').forEach(s => spy.observe(s));
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
})();

/* 첫 화면 창 안의 로고 인트로 — 관리 페이지를 열 때와 같은 그림·소리(src/Gravity.Server/wwwroot/index.html). 보일 때 소리 없이 한 번 재생하고
   한눈에 화면으로 이어진다. '움직임 줄이기'나 자바스크립트 없는 곳에서는 처음부터 한눈에 화면만 보인다. */
(() => {
'use strict';
function introSvg(){
  const sp='calcMode="spline" keyTimes="0;1" keySplines=".55 0 .2 1"',ease='calcMode="spline" keyTimes="0;1" keySplines=".16 1 .3 1"';
  return `<svg viewBox="0 0 24 24" aria-hidden="true"><g transform="translate(12 12) scale(0.82) translate(-12 -12)">
<path id="giOrbit" pathLength="30" d="M12.8 9.2C10.4 7.6 6.8 8.6 5.6 11.6C4.2 15.2 6.6 19.4 11.4 19.6C17.8 19.8 22.6 12.6 20.4 6.2" fill="none" stroke="#6EA8FF" stroke-opacity=".55" stroke-width="1.2" stroke-linecap="round" stroke-dasharray="30" stroke-dashoffset="30"><animate attributeName="stroke-dashoffset" from="30" to="0" begin="indefinite" data-at=".3" dur="2s" fill="freeze" ${sp}/></path>
<circle cx="12.6" cy="13.6" r="0" fill="#6EA8FF"><animate attributeName="r" from="0" to="3.4" begin="indefinite" data-at="0" dur="1.2s" fill="freeze" ${ease}/></circle>
<circle cx="20.4" cy="6.2" r="1.6" fill="none" stroke="#E8B04B" stroke-width=".4" opacity="0"><animate attributeName="r" from="1.6" to="6" begin="indefinite" data-at="2.3" dur="1.3s" fill="freeze" ${ease}/><animate attributeName="opacity" from=".85" to="0" begin="indefinite" data-at="2.3" dur="1.3s" fill="freeze"/></circle>
<circle r="1.6" fill="#E8B04B" opacity="0"><animate attributeName="opacity" from="0" to="1" begin="indefinite" data-at=".3" dur=".35s" fill="freeze"/><animateMotion begin="indefinite" data-at=".3" dur="2s" fill="freeze" ${sp}>
<mpath href="#giOrbit"/></animateMotion></circle>
</g></svg>`;
}
/** 낮은 '중력' 소리(파일 없이 Web Audio): 서브 베이스가 부풀고 → 끌려 드는 울림 → 달이 닿을 때(약 2.3초) 쿵 + 잔향 → 낮은 5도 꼬리.
    브라우저가 첫 클릭 전 소리를 막으면 무음으로 움직임만 간다(로고를 눌러 다시 보면 소리 남). */
function introSound(){
  const AC=window.AudioContext||window.webkitAudioContext;if(!AC)return null;
  let c;try{c=new AC();}catch(e){return null;}
  try{
    const t0=c.currentTime+.05,T0=t0+2.3,comp=c.createDynamicsCompressor(),out=c.createGain();
    comp.threshold.value=-18;comp.ratio.value=4;out.gain.value=.8;comp.connect(out);out.connect(c.destination);
    const gain=(pts,dst)=>{const g=c.createGain();g.gain.setValueAtTime(0,pts[0][0]);pts.slice(1).forEach(([t,v,ex])=>ex?g.gain.exponentialRampToValueAtTime(v,t):g.gain.linearRampToValueAtTime(v,t));(dst||[comp]).forEach(d=>g.connect(d));return g;};
    const osc=(type,f,a,b)=>{const o=c.createOscillator();o.type=type;if(Array.isArray(f)){o.frequency.setValueAtTime(f[0],a);o.frequency.exponentialRampToValueAtTime(f[1],f[2]);}else o.frequency.value=f;o.start(a);o.stop(b);return o;};
    const noise=sec=>{const b=c.createBuffer(1,Math.max(1,c.sampleRate*sec|0),c.sampleRate),d=b.getChannelData(0);for(let i=0;i<d.length;i++)d[i]=Math.random()*2-1;const n=c.createBufferSource();n.buffer=b;return n;};
    const lowpass=(f0,f1,t1,q)=>{const f=c.createBiquadFilter();f.type='lowpass';f.Q.value=q||.7;f.frequency.setValueAtTime(f0,t0);if(f1)f.frequency.exponentialRampToValueAtTime(f1,t1);return f;};
    // 만든 잔향(2.5초 합성 임펄스)
    const rv=c.createConvolver(),len=c.sampleRate*2.5|0,ib=c.createBuffer(2,len,c.sampleRate);
    for(let ch=0;ch<2;ch++){const d=ib.getChannelData(ch);for(let i=0;i<len;i++)d[i]=(Math.random()*2-1)*Math.pow(1-i/len,3);}
    rv.buffer=ib;const wet=c.createGain();wet.gain.value=.4;rv.connect(wet);wet.connect(comp);
    // ① 서브 베이스 사인 55→32Hz, 0~2.2초 부풀기
    osc('sine',[55,32,t0+2.2],t0,t0+2.7).connect(gain([[t0,0],[t0+1.9,.55],[t0+2.6,.001,1]]));
    // ② 톱니 2개(±7센트) → 저역 필터 900→120Hz(끌려 드는 울림)
    const lp=lowpass(900,120,t0+2.2,5);lp.connect(gain([[t0,0],[t0+.7,.1],[t0+2.1,.14],[t0+2.5,.001,1]]));
    [-7,7].forEach(dt=>{const o=osc('sawtooth',55,t0,t0+2.6);o.detune.value=dt;o.connect(lp);});
    // ③ 저역 걸린 잡음 휘익, 점점 커짐
    const n1=noise(2.5),nf=lowpass(250,1000,t0+2.25,1.2);n1.connect(nf);nf.connect(gain([[t0,0],[t0+2.2,.2],[t0+2.35,0]]));n1.start(t0);
    // ④ 달 도착 쿵: 사인 70→28Hz 0.6초 + 짧은 잡음, 둘 다 잔향으로도
    osc('sine',[70,28,T0+.6],T0,T0+.7).connect(gain([[T0,0],[T0+.012,.95],[T0+.6,.001,1]],[comp,rv]));
    const n2=noise(.2),nf2=c.createBiquadFilter();nf2.type='lowpass';nf2.frequency.value=1400;n2.connect(nf2);nf2.connect(gain([[T0,0],[T0+.005,.4],[T0+.14,.001,1]],[comp,rv]));n2.start(T0);
    // ⑤ 낮은 5도 화음 꼬리(55·82Hz) 3초 감쇠
    [[55,.16],[82.4,.09]].forEach(([f,v])=>osc('sine',f,T0,T0+3.1).connect(gain([[T0,0],[T0+.1,v],[T0+3,.001,1]],[comp,rv])));
    return {stop(sec){try{const t=c.currentTime;out.gain.cancelScheduledValues(t);out.gain.setValueAtTime(out.gain.value,t);out.gain.linearRampToValueAtTime(0,t+sec);setTimeout(()=>{try{c.close();}catch(e){}},sec*1000+150);}catch(e){}}};
  }catch(e){try{c.close();}catch(_){}return null;}
}

function start() {
  const screen = document.getElementById('heroScreen'), button = document.getElementById('replay');
  if (!screen || !screen.animate) return;
  let sound = null, timer = 0, cover = null;
  const clear = () => { clearTimeout(timer); if (sound) sound.stop(.2); if (cover) cover.remove(); sound = cover = null; };
  const play = loud => {
    clear();
    const el = cover = document.createElement('div');
    el.className = 'intro'; el.setAttribute('aria-hidden', 'true');
    el.innerHTML = introSvg() + '<b>Gravity<small><span class="ko">봇 스폰 · 장비</span><span class="en">Bot spawns · loadouts</span></small></b>';
    screen.append(el);
    el.querySelector('b').animate([{ opacity: 0, transform: 'translateY(10px)' }, { opacity: 1, transform: 'none' }], { duration: 900, delay: 2100, easing: 'cubic-bezier(.16,1,.3,1)', fill: 'backwards' });
    el.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 1200, delay: 5000, easing: 'cubic-bezier(.4,0,.2,1)', fill: 'forwards' });
    if (loud) sound = introSound();
    timer = setTimeout(() => { if (sound) sound.stop(.6); sound = null; clear(); }, 6250);
    requestAnimationFrame(() => el.querySelectorAll('[data-at]').forEach(x => { try { x.beginElementAt(+x.getAttribute('data-at')); } catch (e) { } }));
  };
  button.hidden = false;
  button.addEventListener('click', () => play(true));
  if (matchMedia('(prefers-reduced-motion: reduce)').matches || !('IntersectionObserver' in window)) return;
  const seen = new IntersectionObserver(es => { if (es.some(e => e.isIntersecting)) { seen.disconnect(); play(false); } }, { threshold: .4 });
  seen.observe(screen);
}
if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
