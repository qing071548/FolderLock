/* FolderLock — standalone guide page interactions */
(() => {
  const $ = (selector, context = document) => context.querySelector(selector);
  const $$ = (selector, context = document) => Array.from(context.querySelectorAll(selector));
  const body = document.body;
  const header = $('#siteHeader');
  const progress = $('#scrollProgress');
  const navToggle = $('#navToggle');
  const primaryNav = $('#primaryNav');
  const mobileQuery = window.matchMedia('(max-width: 900px)');

  /* ---------------------------------------------------------------
     Mobile navigation (same behaviour as the homepage)
     --------------------------------------------------------------- */
  function setMenu(open) {
    if (!navToggle || !primaryNav) return;
    const isOpen = Boolean(open) && mobileQuery.matches;
    primaryNav.classList.toggle('is-open', isOpen);
    navToggle.setAttribute('aria-expanded', isOpen ? 'true' : 'false');
    navToggle.setAttribute('aria-label', isOpen ? '关闭菜单' : '打开菜单');
    body.classList.toggle('nav-open', isOpen);
  }

  if (navToggle && primaryNav) {
    navToggle.addEventListener('click', () => {
      setMenu(navToggle.getAttribute('aria-expanded') !== 'true');
    });
    primaryNav.addEventListener('click', (event) => {
      if (event.target.closest('a')) setMenu(false);
    });
    document.addEventListener('click', (event) => {
      if (navToggle.getAttribute('aria-expanded') !== 'true') return;
      if (primaryNav.contains(event.target) || navToggle.contains(event.target)) return;
      setMenu(false);
    });
    document.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && navToggle.getAttribute('aria-expanded') === 'true') {
        setMenu(false);
        navToggle.focus();
      }
    });
    mobileQuery.addEventListener('change', () => setMenu(false));
  }

  /* ---------------------------------------------------------------
     Reading progress, compact header, TOC highlight
     --------------------------------------------------------------- */
  const tocLinks = $$('.doc-toc a[data-toc-link]');
  const tocTargets = tocLinks
    .map((link) => {
      const id = (link.getAttribute('href') || '').slice(1);
      const target = id ? document.getElementById(id) : null;
      return target ? { link, target } : null;
    })
    .filter(Boolean);

  let scrollTicking = false;

  function updateOnScroll() {
    scrollTicking = false;
    const y = window.scrollY || window.pageYOffset || 0;
    const doc = document.documentElement;
    const max = Math.max(1, doc.scrollHeight - window.innerHeight);

    if (header) header.classList.toggle('scrolled', y > 18);
    if (progress) progress.style.width = `${Math.min(100, Math.max(0, (y / max) * 100)).toFixed(2)}%`;

    if (tocTargets.length) {
      let current = null;
      for (const item of tocTargets) {
        if (item.target.getBoundingClientRect().top <= 148) current = item;
      }
      if (max - y <= 4) current = tocTargets[tocTargets.length - 1];
      for (const item of tocTargets) {
        item.link.classList.toggle('is-active', current !== null && item === current);
      }
    }
  }

  function requestScrollUpdate() {
    if (scrollTicking) return;
    scrollTicking = true;
    window.requestAnimationFrame(updateOnScroll);
  }

  window.addEventListener('scroll', requestScrollUpdate, { passive: true });
  window.addEventListener('resize', requestScrollUpdate, { passive: true });
  updateOnScroll();

  /* Collapse the mobile TOC after choosing a destination. */
  const mobileToc = $('.doc-toc-mobile');
  if (mobileToc) {
    mobileToc.addEventListener('click', (event) => {
      if (event.target.closest('a')) mobileToc.removeAttribute('open');
    });
  }

  /* ---------------------------------------------------------------
     Copy command buttons + toast
     --------------------------------------------------------------- */
  const toast = $('#toast');
  let toastTimer = 0;

  function showToast(message) {
    if (!toast) return;
    toast.textContent = message;
    toast.classList.add('is-visible');
    window.clearTimeout(toastTimer);
    toastTimer = window.setTimeout(() => toast.classList.remove('is-visible'), 2200);
  }

  async function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      try {
        await navigator.clipboard.writeText(text);
        return true;
      } catch (error) {
        /* fall through to the legacy path */
      }
    }
    const helper = document.createElement('textarea');
    helper.value = text;
    helper.setAttribute('readonly', '');
    helper.style.position = 'fixed';
    helper.style.left = '-9999px';
    helper.style.top = '0';
    document.body.appendChild(helper);
    helper.select();
    let ok = false;
    try {
      ok = document.execCommand('copy');
    } catch (error) {
      ok = false;
    }
    helper.remove();
    return ok;
  }

  $$('[data-copy-code]').forEach((button) => {
    const label = $('span', button);
    const original = label ? label.textContent : '复制命令';
    let resetTimer = 0;
    button.addEventListener('click', async () => {
      const shell = button.closest('.doc-code-shell');
      const code = shell ? $('.doc-code code', shell) : null;
      if (!code) return;
      const ok = await copyText(code.innerText.trimEnd());
      if (!label) return;
      button.classList.toggle('is-copied', ok);
      label.textContent = ok ? '已复制' : '复制失败';
      showToast(ok ? '命令行已复制到剪贴板' : '复制失败，请手动选择命令复制');
      window.clearTimeout(resetTimer);
      resetTimer = window.setTimeout(() => {
        button.classList.remove('is-copied');
        label.textContent = original;
      }, 1800);
    });
  });

  /* ---------------------------------------------------------------
     Very light pointer parallax for the fixed Luminous scene
     --------------------------------------------------------------- */
  const sceneBg = $('.scene-bg');
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (sceneBg && !reduceMotion) {
    let pointerTicking = false;
    let px = 0;
    let py = 0;
    const applyPointer = () => {
      pointerTicking = false;
      sceneBg.style.setProperty('--px', px.toFixed(3));
      sceneBg.style.setProperty('--py', py.toFixed(3));
    };
    window.addEventListener(
      'pointermove',
      (event) => {
        px = event.clientX / Math.max(1, window.innerWidth) - 0.5;
        py = event.clientY / Math.max(1, window.innerHeight) - 0.5;
        if (!pointerTicking) {
          pointerTicking = true;
          window.requestAnimationFrame(applyPointer);
        }
      },
      { passive: true }
    );
  }
})();
