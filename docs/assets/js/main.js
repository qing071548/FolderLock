/* FolderLock — Official website interactions
   No external dependencies. Works from file:// and any static host. */
(function () {
  'use strict';

  const root = document.documentElement;
  const body = document.body;
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const $ = (sel, ctx) => (ctx || document).querySelector(sel);
  const $$ = (sel, ctx) => Array.from((ctx || document).querySelectorAll(sel));

  /* ---------------------------------------------------------------------
     Header: compact on scroll + reading progress
  --------------------------------------------------------------------- */
  const header = $('#siteHeader');
  const progress = $('#scrollProgress');
  const navLinks = $$('.main-nav a[data-nav]');
  const spySections = navLinks
    .map((link) => {
      const id = link.getAttribute('href');
      return id && id.charAt(0) === '#' ? { link, section: $(id) } : null;
    })
    .filter((item) => item && item.section);

  let scrollQueued = false;

  function onScrollFrame() {
    scrollQueued = false;
    const y = window.scrollY || window.pageYOffset || 0;
    const doc = document.documentElement;
    const max = Math.max(1, doc.scrollHeight - window.innerHeight);

    if (header) header.classList.toggle('scrolled', y > 18);

    if (progress) {
      const ratio = Math.min(1, Math.max(0, y / max));
      progress.style.width = (ratio * 100).toFixed(2) + '%';
      progress.setAttribute('aria-hidden', 'true');
    }

    if (spySections.length) {
      const marker = window.innerHeight * 0.38;
      let current = null;
      for (const item of spySections) {
        if (item.section.getBoundingClientRect().top <= marker) current = item;
      }
      /* The last sections can be short and may never cross the marker
         when the page is viewed on a very tall screen. */
      if (!current && spySections[0].section.getBoundingClientRect().top > marker) current = null;
      if ((window.innerHeight + y) >= doc.scrollHeight - 4) {
        const last = spySections[spySections.length - 1];
        if (last.section.getBoundingClientRect().top < window.innerHeight) current = last;
      }
      for (const item of spySections) {
        const isCurrent = current === item;
        item.link.classList.toggle('is-active', isCurrent);
        if (isCurrent) item.link.setAttribute('aria-current', 'location');
        else item.link.removeAttribute('aria-current');
      }
    }
  }

  function requestScrollFrame() {
    if (scrollQueued) return;
    scrollQueued = true;
    window.requestAnimationFrame(onScrollFrame);
  }

  window.addEventListener('scroll', requestScrollFrame, { passive: true });
  window.addEventListener('resize', requestScrollFrame, { passive: true });
  onScrollFrame();

  /* ---------------------------------------------------------------------
     Mobile navigation
  --------------------------------------------------------------------- */
  const navToggle = $('#navToggle');
  const primaryNav = $('#primaryNav');
  const mobileQuery = window.matchMedia('(max-width: 900px)');

  function setMenu(open, returnFocus) {
    if (!navToggle || !primaryNav) return;
    const isOpen = Boolean(open) && mobileQuery.matches;
    primaryNav.classList.toggle('is-open', isOpen);
    navToggle.setAttribute('aria-expanded', isOpen ? 'true' : 'false');
    navToggle.setAttribute('aria-label', isOpen ? '关闭菜单' : '打开菜单');
    body.classList.toggle('nav-open', isOpen);
    if (!isOpen && returnFocus) navToggle.focus();
  }

  if (navToggle && primaryNav) {
    navToggle.addEventListener('click', () => {
      const isOpen = navToggle.getAttribute('aria-expanded') === 'true';
      setMenu(!isOpen, false);
    });

    primaryNav.addEventListener('click', (event) => {
      if (event.target.closest('a')) setMenu(false, false);
    });

    document.addEventListener('click', (event) => {
      if (navToggle.getAttribute('aria-expanded') !== 'true') return;
      if (primaryNav.contains(event.target) || navToggle.contains(event.target)) return;
      setMenu(false, false);
    });

    document.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && navToggle.getAttribute('aria-expanded') === 'true') {
        setMenu(false, true);
        return;
      }
      /* Simple focus loop while the dropdown is open. */
      if (event.key !== 'Tab' || navToggle.getAttribute('aria-expanded') !== 'true') return;
      const focusable = [navToggle].concat($$('a[href]', primaryNav));
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    });

    const handleViewportChange = () => {
      if (!mobileQuery.matches) setMenu(false, false);
    };
    if (typeof mobileQuery.addEventListener === 'function') {
      mobileQuery.addEventListener('change', handleViewportChange);
    } else if (typeof mobileQuery.addListener === 'function') {
      mobileQuery.addListener(handleViewportChange);
    }
  }

  /* ---------------------------------------------------------------------
     Scroll reveal
  --------------------------------------------------------------------- */
  const revealItems = $$('.reveal');
  if (revealItems.length) {
    if (reduceMotion || !('IntersectionObserver' in window)) {
      revealItems.forEach((el) => el.classList.add('is-visible'));
    } else {
      const revealObserver = new IntersectionObserver((entries, observer) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) return;
          entry.target.classList.add('is-visible');
          observer.unobserve(entry.target);
        });
      }, { threshold: 0.12, rootMargin: '0px 0px -5% 0px' });

      revealItems.forEach((el) => revealObserver.observe(el));

      /* Anything already on-screen at load should reveal immediately. */
      window.requestAnimationFrame(() => {
        revealItems.forEach((el) => {
          const rect = el.getBoundingClientRect();
          if (rect.top < window.innerHeight * 0.96 && rect.bottom > 0) {
            el.classList.add('is-visible');
          }
        });
      });
    }
  }

  /* ---------------------------------------------------------------------
     Hero: pointer-follow glow + gentle 3D tilt of the app screenshot
  --------------------------------------------------------------------- */
  const hero = $('.hero');
  const tiltTarget = $('[data-tilt]');
  const heroVisual = $('.hero-visual');
  const finePointer = window.matchMedia('(hover: hover) and (pointer: fine)').matches;

  if (hero && finePointer && !reduceMotion) {
    let glowQueued = false;
    let pendingX = 0;
    let pendingY = 0;
    hero.addEventListener('pointermove', (event) => {
      if (event.pointerType && event.pointerType !== 'mouse') return;
      const rect = hero.getBoundingClientRect();
      pendingX = Math.max(0, Math.min(100, ((event.clientX - rect.left) / rect.width) * 100));
      pendingY = Math.max(0, Math.min(100, ((event.clientY - rect.top) / rect.height) * 100));
      if (glowQueued) return;
      glowQueued = true;
      window.requestAnimationFrame(() => {
        glowQueued = false;
        hero.style.setProperty('--mx', pendingX.toFixed(1) + '%');
        hero.style.setProperty('--my', pendingY.toFixed(1) + '%');
      });
    });
  }

  if (tiltTarget && heroVisual && finePointer && !reduceMotion) {
    let tiltFrame = 0;
    let lastEvent = null;
    const baseTransform = 'perspective(1200px) rotateX(1.5deg) rotateY(-5deg)';

    const paintTilt = () => {
      tiltFrame = 0;
      if (!lastEvent) {
        tiltTarget.style.transform = '';
        return;
      }
      const rect = heroVisual.getBoundingClientRect();
      const nx = (lastEvent.clientX - (rect.left + rect.width / 2)) / (rect.width / 2);
      const ny = (lastEvent.clientY - (rect.top + rect.height / 2)) / (rect.height / 2);
      const clamp = (value) => Math.max(-1, Math.min(1, value));
      const rotateY = (-5 + clamp(nx) * 7).toFixed(2);
      const rotateX = (1.5 - clamp(ny) * 6).toFixed(2);
      tiltTarget.style.transform = `perspective(1200px) rotateX(${rotateX}deg) rotateY(${rotateY}deg) translateZ(0)`;
    };

    heroVisual.addEventListener('pointermove', (event) => {
      if (event.pointerType && event.pointerType !== 'mouse') return;
      lastEvent = { clientX: event.clientX, clientY: event.clientY };
      if (!tiltFrame) tiltFrame = window.requestAnimationFrame(paintTilt);
    });

    heroVisual.addEventListener('pointerleave', () => {
      lastEvent = null;
      if (!tiltFrame) tiltFrame = window.requestAnimationFrame(paintTilt);
    });

    /* Reset if the pointer is released outside the visual. */
    window.addEventListener('blur', () => {
      lastEvent = null;
      tiltTarget.style.transform = '';
    });

    /* Expose the resting transform for debugging / tests without relying on it. */
    tiltTarget.dataset.baseTransform = baseTransform;
  }

  /* ---------------------------------------------------------------------
     Gallery tabs
  --------------------------------------------------------------------- */
  const tabButtons = $$('.tab-btn[data-tab]');
  const shotPanels = $$('.shot-panel[data-panel]');

  function activateTab(name, focusTab) {
    tabButtons.forEach((tab) => {
      const selected = tab.dataset.tab === name;
      tab.setAttribute('aria-selected', selected ? 'true' : 'false');
      tab.tabIndex = selected ? 0 : -1;
      if (selected && focusTab) tab.focus();
    });
    shotPanels.forEach((panel) => {
      const active = panel.dataset.panel === name;
      panel.hidden = !active;
    });
  }

  if (tabButtons.length) {
    tabButtons.forEach((tab) => {
      tab.addEventListener('click', () => activateTab(tab.dataset.tab, false));
      tab.addEventListener('keydown', (event) => {
        const key = event.key;
        if (['ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp', 'Home', 'End'].indexOf(key) === -1) return;
        event.preventDefault();
        const current = tabButtons.indexOf(tab);
        let next = current;
        if (key === 'ArrowRight' || key === 'ArrowDown') next = (current + 1) % tabButtons.length;
        else if (key === 'ArrowLeft' || key === 'ArrowUp') next = (current - 1 + tabButtons.length) % tabButtons.length;
        else if (key === 'Home') next = 0;
        else if (key === 'End') next = tabButtons.length - 1;
        activateTab(tabButtons[next].dataset.tab, true);
      });
    });

    /* Make sure only one panel is visible even if the page is restored with
       an unexpected state. */
    const initial = tabButtons.find((tab) => tab.getAttribute('aria-selected') === 'true') || tabButtons[0];
    activateTab(initial.dataset.tab, false);

    /* Warm up the other screenshots after first paint so tab switching feels
       instant and does not flicker. */
    window.addEventListener('load', () => {
      shotPanels.forEach((panel) => {
        const img = $('img', panel);
        if (!img) return;
        const preload = new Image();
        preload.src = img.currentSrc || img.src;
      });
    }, { once: true });
  }

  /* ---------------------------------------------------------------------
     Lightbox
  --------------------------------------------------------------------- */
  const lightbox = $('#lightbox');
  const lightboxImage = $('#lightboxImage');
  const lightboxCaption = $('#lightboxCaption');
  const lightboxClose = $('#lightboxClose');
  const shotButtons = $$('.shot-button[data-shot]');
  const shotData = {};

  shotButtons.forEach((button) => {
    const name = button.dataset.shot;
    const panel = button.closest('.shot-panel');
    const img = $('img', button);
    const caption = panel ? $('.shot-caption', panel) : null;
    if (!name || !img) return;
    shotData[name] = {
      src: img.getAttribute('src'),
      alt: img.getAttribute('alt') || '',
      caption: caption ? caption.textContent.trim() : (img.getAttribute('alt') || '')
    };
  });

  function openLightbox(name) {
    const item = shotData[name];
    if (!lightbox || !item || typeof lightbox.showModal !== 'function') return;
    if (lightbox.open) return;
    if (lightboxImage) {
      lightboxImage.src = item.src;
      lightboxImage.alt = item.alt;
    }
    if (lightboxCaption) lightboxCaption.textContent = item.caption;
    lightbox.showModal();
  }

  function closeLightbox() {
    if (lightbox && lightbox.open && typeof lightbox.close === 'function') lightbox.close();
  }

  if (lightbox) {
    shotButtons.forEach((button) => {
      button.addEventListener('click', () => openLightbox(button.dataset.shot));
    });

    if (lightboxClose) lightboxClose.addEventListener('click', closeLightbox);

    /* A click on the dialog element itself (outside its inner card) closes. */
    lightbox.addEventListener('click', (event) => {
      if (event.target === lightbox) closeLightbox();
    });

    /* Escape is native for showModal(); also cover browsers that do not
       dispatch a close event in the same way. */
    lightbox.addEventListener('cancel', (event) => {
      event.preventDefault();
      closeLightbox();
    });

    lightbox.addEventListener('close', () => {
      body.classList.remove('lightbox-open');
    });

    lightbox.addEventListener('click', (event) => {
      const inner = $('.lightbox-inner', lightbox);
      if (inner && !inner.contains(event.target)) closeLightbox();
    });
  }

  /* ---------------------------------------------------------------------
     Copy SHA-256
  --------------------------------------------------------------------- */
  const toast = $('#toast');
  let toastTimer = 0;
  const copyTimers = new WeakMap();

  function showToast(message, duration) {
    if (!toast) return;
    window.clearTimeout(toastTimer);
    toast.textContent = message;
    toast.classList.add('is-visible');
    toastTimer = window.setTimeout(() => {
      toast.classList.remove('is-visible');
    }, typeof duration === 'number' ? duration : 2300);
  }

  function fallbackCopy(text) {
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.setAttribute('aria-hidden', 'true');
    area.style.position = 'fixed';
    area.style.top = '-1000px';
    area.style.left = '-1000px';
    area.style.opacity = '0';
    body.appendChild(area);
    const selection = document.getSelection();
    const previousRange = selection && selection.rangeCount > 0 ? selection.getRangeAt(0) : null;
    area.focus({ preventScroll: true });
    area.select();
    area.setSelectionRange(0, area.value.length);
    let ok = false;
    try {
      ok = document.execCommand('copy');
    } catch (error) {
      ok = false;
    }
    body.removeChild(area);
    if (previousRange && selection) {
      selection.removeAllRanges();
      selection.addRange(previousRange);
    }
    const active = document.activeElement;
    if (active && typeof active.blur === 'function') active.blur();
    return ok;
  }

  function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      return navigator.clipboard.writeText(text).then(
        () => true,
        () => fallbackCopy(text)
      );
    }
    return Promise.resolve(fallbackCopy(text));
  }

  const copyButtons = $$('.copy-btn[data-copy]');
  copyButtons.forEach((button) => {
    const label = $('span', button);
    if (label) label.textContent = '复制 SHA-256';
    button.setAttribute('aria-label', '复制 SHA-256 校验值');

    button.addEventListener('click', () => {
      const text = button.getAttribute('data-copy') || '';
      if (!text) return;
      copyText(text).then((success) => {
        if (!success) {
          showToast('复制失败，请手动选中校验值复制');
          return;
        }
        window.clearTimeout(copyTimers.get(button));
        button.classList.add('is-copied');
        button.setAttribute('aria-label', 'SHA-256 校验值已复制');
        if (label) label.textContent = '已复制';
        showToast('SHA-256 校验值已复制到剪贴板');
        const timer = window.setTimeout(() => {
          button.classList.remove('is-copied');
          button.setAttribute('aria-label', '复制 SHA-256 校验值');
          if (label) label.textContent = '复制 SHA-256';
        }, 2200);
        copyTimers.set(button, timer);
      });
    });
  });

  /* ---------------------------------------------------------------------
     Luminous 3D scene: pointer parallax for the floating glass objects
  --------------------------------------------------------------------- */
  const sceneBg = $('.scene-bg');
  if (sceneBg && finePointer && !reduceMotion) {
    let sceneQueued = false;
    let sceneX = 0;
    let sceneY = 0;

    const paintScene = () => {
      sceneQueued = false;
      sceneBg.style.setProperty('--px', sceneX.toFixed(3));
      sceneBg.style.setProperty('--py', sceneY.toFixed(3));
    };

    window.addEventListener('pointermove', (event) => {
      if (event.pointerType && event.pointerType !== 'mouse') return;
      sceneX = Math.max(-1, Math.min(1, (event.clientX / window.innerWidth - 0.5) * 2));
      sceneY = Math.max(-1, Math.min(1, (event.clientY / window.innerHeight - 0.5) * 2));
      if (sceneQueued) return;
      sceneQueued = true;
      window.requestAnimationFrame(paintScene);
    }, { passive: true });

    document.documentElement.addEventListener('mouseleave', () => {
      sceneX = 0;
      sceneY = 0;
      if (!sceneQueued) {
        sceneQueued = true;
        window.requestAnimationFrame(paintScene);
      }
    });
  }

  /* ---------------------------------------------------------------------
     Small niceties
  --------------------------------------------------------------------- */
  /* Keep footer year current if an element opts in with [data-current-year]. */
  const yearTargets = $$('[data-current-year]');
  if (yearTargets.length) {
    const year = String(new Date().getFullYear());
    yearTargets.forEach((el) => { el.textContent = year; });
  }

  /* Lightbox and nav: close the menu before a wide layout is restored. */
  window.addEventListener('resize', () => {
    if (!mobileQuery.matches && navToggle && navToggle.getAttribute('aria-expanded') === 'true') {
      setMenu(false, false);
    }
  }, { passive: true });

  /* Expose a tiny read-only surface for automated smoke tests and curious
     developers. It is not required by the page itself. */
  window.FolderLockSite = Object.freeze({
    activateTab: (name) => activateTab(name, false),
    openLightbox: (name) => openLightbox(name),
    closeLightbox: () => closeLightbox(),
    showToast: (message) => showToast(message)
  });
})();
