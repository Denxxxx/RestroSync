/**
 * RestroSync Admin layout — sidebar & navbar behavior.
 *
 * - On desktop (>= 1024px) the sidebar is shown by default and pushes the content.
 *   The burger button can toggle it closed (content expands to full width).
 * - On mobile (< 1024px) the sidebar is off-canvas and hidden by default.
 *   The burger button slides it in over an dimmed backdrop.
 * - The sidebar automatically collapses when the viewport shrinks to mobile size.
 * - Esc closes the sidebar; tapping a nav link closes it on mobile.
 */
(() => {
  'use strict';

  const sidebar = document.getElementById('app-sidebar');
  const backdrop = document.getElementById('sidebar-backdrop');
  const content = document.getElementById('app-content');
  const burger = document.getElementById('sidebar-toggle');
  const closeBtn = document.getElementById('sidebar-close');

  if (!sidebar) return;

  const mq = window.matchMedia('(min-width: 1024px)');
  const isDesktop = () => mq.matches;

  // Remove the responsive class so the runtime classes fully control the state.
  sidebar.classList.remove('lg:translate-x-0');

  const setOpen = (open) => {
    sidebar.classList.toggle('-translate-x-full', !open);
    sidebar.classList.toggle('translate-x-0', open);
    document.body.dataset.sidebar = open ? 'open' : 'closed';
    burger?.setAttribute('aria-expanded', String(open));

    if (isDesktop()) {
      // On desktop the sidebar pushes the content; expand content when it's closed.
      content?.classList.toggle('lg:pl-72', open);
    } else {
      // On mobile show/hide the dimmed backdrop and lock page scroll.
      backdrop?.classList.toggle('hidden', !open);
      document.body.classList.toggle('overflow-hidden', open);
    }
  };

  const isOpen = () => document.body.dataset.sidebar === 'open';

  burger?.addEventListener('click', () => setOpen(!isOpen()));
  closeBtn?.addEventListener('click', () => setOpen(false));
  backdrop?.addEventListener('click', () => setOpen(false));

  // Close the off-canvas sidebar after tapping a nav link on mobile.
  sidebar.querySelectorAll('a[href]').forEach((link) => {
    link.addEventListener('click', () => {
      if (!isDesktop()) setOpen(false);
    });
  });

  // Close with Escape.
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') setOpen(false);
  });

  // Auto-collapse when shrinking to mobile, auto-expand when growing to desktop.
  mq.addEventListener('change', () => setOpen(isDesktop()));

  // Initial state.
  setOpen(isDesktop());
})();

/**
 * Custom confirmation dialog.
 *
 * Any <form data-confirm="Message text" data-confirm-ok="Button label"> that is
 * submitted will open the styled dialog instead of the native window.confirm.
 * On "Confirm" the form is submitted natively. Esc / backdrop / Cancel closes it.
 */
(() => {
  'use strict';

  const modal = document.getElementById('confirm-modal');
  const messageEl = document.getElementById('confirm-message');
  const okBtn = document.getElementById('confirm-ok');
  if (!modal) return;

  let pendingForm = null;
  let pendingSubmitter = null;

  const openConfirm = (message, okLabel) => {
    if (messageEl) messageEl.textContent = message;
    if (okBtn && okLabel) okBtn.textContent = okLabel;
    modal.classList.remove('hidden');
    modal.classList.add('flex');
    modal.setAttribute('aria-hidden', 'false');
    okBtn?.focus();
  };

  const closeConfirm = () => {
    modal.classList.add('hidden');
    modal.classList.remove('flex');
    modal.setAttribute('aria-hidden', 'true');
    pendingForm = null;
    pendingSubmitter = null;
  };

  modal.querySelectorAll('[data-confirm-close]').forEach((el) =>
    el.addEventListener('click', closeConfirm));

  okBtn?.addEventListener('click', () => {
    const form = pendingForm;
    const submitter = pendingSubmitter;
    closeConfirm();
    if (!form) return;
    // Flag so the submit interceptor lets this one through.
    form.dataset.confirmHandled = 'true';
    if (submitter) {
      form.requestSubmit(submitter);
    } else {
      form.requestSubmit();
    }
  });

  // Escape closes the dialog.
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && !modal.classList.contains('hidden')) closeConfirm();
  });

  // Intercept submits on forms that opted in with data-confirm.
  document.addEventListener('submit', (e) => {
    const form = e.target;
    if (!form || !form.matches || !form.matches('form[data-confirm]')) return;

    if (form.dataset.confirmHandled === 'true') {
      delete form.dataset.confirmHandled;
      return;
    }

    e.preventDefault();
    pendingForm = form;
    pendingSubmitter = e.submitter || null;
    const okLabel = form.dataset.confirmOk || e.submitter?.dataset?.confirmOk || null;
    openConfirm(form.dataset.confirm || 'Are you sure?', okLabel);
  });
})();

/**
 * Hover/focus tooltips for icon-only controls.
 *
 * Any element with data-tooltip="Label" (keep the matching aria-label for screen
 * readers) shows the label on hover and on keyboard focus.
 *
 * The label is ONE position:fixed element appended to <body>, not a CSS ::after on
 * the trigger. A pseudo-element is laid out inside its trigger, so for the right-most
 * table column it stuck out past the table edge and enlarged the scrollable area of the
 * surrounding .overflow-x-auto wrapper — that made a horizontal scrollbar pop up under
 * the table as soon as you hovered the actions (and clipped labels at the container's
 * top edge). A fixed element is outside that flow, so it can never cause overflow, and
 * it is clamped to the viewport / flipped below when there is no room above.
 */
(() => {
  'use strict';

  const ATTR = 'data-tooltip';
  const GAP = 8;       // distance between trigger and label
  const EDGE = 8;      // minimum distance from the viewport edges

  let tip = null;
  let current = null;
  let hideTimer = null;

  const ensureTip = () => {
    if (tip) return tip;
    tip = document.createElement('div');
    tip.id = 'rs-tooltip';
    tip.setAttribute('role', 'tooltip');
    tip.hidden = true;
    Object.assign(tip.style, {
      position: 'fixed',
      top: '0',
      left: '0',
      zIndex: '80',
      display: 'none',
      maxWidth: '280px',
      padding: '4px 9px',
      borderRadius: '6px',
      background: 'rgba(15, 23, 42, 0.95)',
      color: '#fff',
      fontSize: '11px',
      fontWeight: '500',
      lineHeight: '1.3',
      letterSpacing: '0.01em',
      textAlign: 'center',
      boxShadow: '0 4px 10px -2px rgba(0, 0, 0, 0.35)',
      pointerEvents: 'none'
    });
    document.body.appendChild(tip);
    return tip;
  };

  const hide = () => {
    window.clearTimeout(hideTimer);
    hideTimer = null;
    if (tip) {
      tip.style.display = 'none';
      tip.hidden = true;
    }
    current = null;
  };

  const show = (el) => {
    const text = el.getAttribute(ATTR);
    if (!text) return;

    window.clearTimeout(hideTimer);
    hideTimer = null;
    current = el;

    const node = ensureTip();
    node.textContent = text;
    node.hidden = false;
    node.style.display = 'block';

    // Measure after the text is in the DOM, then place centred above the trigger.
    const r = el.getBoundingClientRect();
    const t = node.getBoundingClientRect();

    let top = r.top - t.height - GAP;
    if (top < EDGE) top = r.bottom + GAP;            // flip below when there's no room above

    let left = r.left + r.width / 2 - t.width / 2;   // centred
    left = Math.max(EDGE, Math.min(left, window.innerWidth - t.width - EDGE));

    node.style.top = `${Math.round(top)}px`;
    node.style.left = `${Math.round(left)}px`;
  };

  const triggerOf = (node) =>
    node instanceof Element ? node.closest(`[${ATTR}]`) : null;

  document.addEventListener('mouseover', (e) => {
    const el = triggerOf(e.target);
    if (!el || el === current) return;
    show(el);
  });

  document.addEventListener('mouseout', (e) => {
    const el = triggerOf(e.target);
    if (!el) return;
    // Moving within the same trigger (e.g. svg -> path) is not a real exit.
    if (e.relatedTarget && el.contains(e.relatedTarget)) return;
    hideTimer = window.setTimeout(hide, 60);
  });

  document.addEventListener('focusin', (e) => {
    const el = triggerOf(e.target);
    if (el) show(el);
  });
  document.addEventListener('focusout', hide);

  // A fixed label would detach from its trigger while the page scrolls — just hide it.
  window.addEventListener('scroll', hide, true);
  window.addEventListener('resize', hide);
  document.addEventListener('click', hide);
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape') hide();
  });
})();
