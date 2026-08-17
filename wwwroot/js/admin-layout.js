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
