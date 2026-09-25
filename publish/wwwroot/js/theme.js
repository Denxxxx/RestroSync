/**
 * RestroSync Admin — light / dark mode toggle.
 *
 * - Applies the `dark` class on <html> before first paint (no theme flash).
 * - Persists the user's choice in localStorage under 'restrosync-theme'.
 * - Falls back to the OS `prefers-color-scheme` when nothing is stored.
 * - The toggle button lives in the admin navbar (#theme-toggle) with
 *   sun/moon Heroicons that swap to match the active theme.
 */
(() => {
  'use strict';

  const STORAGE_KEY = 'restrosync-theme';
  const root = document.documentElement;

  const getStored = () => {
    try {
      return localStorage.getItem(STORAGE_KEY);
    } catch {
      return null;
    }
  };

  const systemPrefersDark = () =>
    window.matchMedia('(prefers-color-scheme: dark)').matches;

  const apply = (dark) => {
    root.classList.toggle('dark', dark);
    root.style.colorScheme = dark ? 'dark' : 'light';
  };

  // Initialize as early as possible to avoid flashing the wrong theme.
  const stored = getStored();
  apply(stored ? stored === 'dark' : systemPrefersDark());

  // Bind the toggle once the navbar exists.
  const initToggle = () => {
    const toggle = document.getElementById('theme-toggle');
    if (!toggle) return;

    const updateIcon = () => {
      const dark = root.classList.contains('dark');
      const sun = toggle.querySelector('[data-icon="sun"]');
      const moon = toggle.querySelector('[data-icon="moon"]');
      if (sun) sun.classList.toggle('hidden', !dark);
      if (moon) moon.classList.toggle('hidden', dark);
      toggle.setAttribute('aria-pressed', String(dark));
      toggle.setAttribute('title', dark ? 'Switch to light mode' : 'Switch to dark mode');
    };

    toggle.addEventListener('click', () => {
      const dark = !root.classList.contains('dark');
      apply(dark);
      try {
        localStorage.setItem(STORAGE_KEY, dark ? 'dark' : 'light');
      } catch {
        /* ignore storage errors (private mode, etc.) */
      }
      updateIcon();
    });

    // Follow the OS theme, but only while the user hasn't chosen explicitly.
    window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', (e) => {
      if (!getStored()) apply(e.matches);
      updateIcon();
    });

    updateIcon();
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initToggle);
  } else {
    initToggle();
  }
})();
