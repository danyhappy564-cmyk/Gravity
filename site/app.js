/* Gravity — 빌드 없는 소개 페이지. 언어 전환(?lang=en, 저장), 사진 탭, 나타나기 효과. */
(() => {
  'use strict';
  const root = document.documentElement;
  const key = 'gravity-site-language';
  const ok = v => v === 'ko' || v === 'en';
  const copy = {
    ko: { title: 'Gravity — SPT 봇 스폰·장비 관리', description: 'SPT 4.1 레이드에 누가, 언제, 어디서, 무엇을 들고 나오는지 웹 화면 한 곳에서 정합니다. 스폰 모듈과 장비 모듈, 설치 방법과 주의할 점을 확인합니다.' },
    en: { title: 'Gravity — Bot spawns & loadouts for SPT', description: 'Decide who shows up in your SPT 4.1 raids, when, where, and with what gear, all from one web page. See the spawn and loadout modules, how to install, and what to know first.' }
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
  let demoStill = matchMedia('(prefers-reduced-motion: reduce)').matches;
  function setDemo(still) {
    const img = document.getElementById('atDemo'), b = document.getElementById('atDemoToggle'); if (!img || !b) return;
    demoStill = still;
    for (const l of ['ko', 'en']) img.setAttribute(`data-src-${l}`, img.getAttribute(`data-src-${l}`).replace(/appletree-(still-)?/, still ? 'appletree-still-' : 'appletree-'));
    img.setAttribute('src', img.getAttribute(`data-src-${lang}`));
    b.setAttribute('aria-pressed', String(still));
    b.querySelector('.ko').textContent = still ? '재생' : '멈추기'; b.querySelector('.en').textContent = still ? 'Play' : 'Pause';
  }

  function init() {
    document.getElementById('atDemoToggle')?.addEventListener('click', () => setDemo(!demoStill));
    if (demoStill) setDemo(true);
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
