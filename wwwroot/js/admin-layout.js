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
