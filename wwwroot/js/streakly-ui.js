/* Streakly UI Helpers — Vanilla JS (theme, sidebar, toasts, clipboard, CSRF, Chart tokens) */
(function () {
    'use strict';

    const THEME_KEY = 'streakly-theme';
    const SIDEBAR_KEY = 'streakly-sidebar-collapsed';

    function getTheme() {
        const stored = localStorage.getItem(THEME_KEY);
        return stored === 'light' ? 'light' : 'dark';
    }

    function applyTheme(theme) {
        const t = theme === 'light' ? 'light' : 'dark';
        document.documentElement.setAttribute('data-theme', t);
        document.documentElement.setAttribute('data-bs-theme', t);
        localStorage.setItem(THEME_KEY, t);

        document.querySelectorAll('[data-theme-label]').forEach(el => {
            el.textContent = t === 'dark' ? 'Light Mode' : 'Dark Mode';
        });
        document.querySelectorAll('[data-theme-icon]').forEach(el => {
            el.className = t === 'dark' ? 'fa-solid fa-sun' : 'fa-solid fa-moon';
        });

        window.dispatchEvent(new CustomEvent('streakly:themechange', { detail: { theme: t } }));
    }

    function toggleTheme() {
        applyTheme(getTheme() === 'dark' ? 'light' : 'dark');
    }

    function getCsrfToken() {
        return document.querySelector('meta[name="csrf-token"]')?.content || '';
    }

    function getChartColors() {
        const style = getComputedStyle(document.documentElement);
        return {
            text: style.getPropertyValue('--text-secondary').trim() || '#A0A8B5',
            textPrimary: style.getPropertyValue('--text-primary').trim() || '#F2F4F7',
            grid: style.getPropertyValue('--border-subtle').trim() || '#2C313A',
            surface: style.getPropertyValue('--bg-surface').trim() || '#191C21',
            ai: style.getPropertyValue('--coach').trim() || '#60A5FA',
            data: style.getPropertyValue('--brand').trim() || '#22C55E',
            success: style.getPropertyValue('--status-success').trim() || '#22C55E',
            warning: style.getPropertyValue('--status-warning').trim() || '#F59E0B',
            danger: style.getPropertyValue('--status-danger').trim() || '#F87171'
        };
    }

    function showToast(message, type) {
        const kind = type === 'error' ? 'error' : (type === 'info' ? 'info' : 'success');
        let container = document.querySelector('.streakly-toast-container');
        if (!container) {
            container = document.createElement('div');
            container.className = 'streakly-toast-container';
            container.setAttribute('aria-live', 'polite');
            document.body.appendChild(container);
        }
        const iconClass = kind === 'error'
            ? 'fa-solid fa-circle-xmark text-danger'
            : kind === 'info'
                ? 'fa-solid fa-circle-info text-info'
                : 'fa-solid fa-circle-check text-success';

        const toast = document.createElement('div');
        toast.className = `streakly-toast ${kind}`;
        const icon = document.createElement('i');
        icon.className = iconClass;
        const text = document.createElement('span');
        text.textContent = message;
        toast.appendChild(icon);
        toast.appendChild(text);
        container.appendChild(toast);

        setTimeout(() => {
            toast.style.opacity = '0';
            toast.style.transform = 'translateY(8px)';
            toast.style.transition = 'opacity 180ms ease, transform 180ms ease';
            setTimeout(() => toast.remove(), 200);
        }, 3200);
    }

    function initSidebar() {
        const collapseBtn = document.getElementById('sidebarCollapseBtn');
        const mobileBtn = document.getElementById('mobileMenuBtn');
        const backdrop = document.getElementById('sidebarBackdrop');

        collapseBtn?.addEventListener('click', function () {
            const collapsed = document.documentElement.classList.toggle('sidebar-collapsed');
            localStorage.setItem(SIDEBAR_KEY, collapsed ? '1' : '0');
            collapseBtn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
        });

        mobileBtn?.addEventListener('click', function () {
            document.body.classList.toggle('sidebar-mobile-open');
        });

        backdrop?.addEventListener('click', function () {
            document.body.classList.remove('sidebar-mobile-open');
        });

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape') {
                document.body.classList.remove('sidebar-mobile-open');
            }
        });
    }

    function initCopyButtons() {
        document.addEventListener('click', async function (e) {
            const btn = e.target.closest('[data-copy-target]');
            if (!btn) return;
            const targetId = btn.getAttribute('data-copy-target');
            const target = document.getElementById(targetId);
            if (!target) return;

            const value = ('value' in target && target.value) ? target.value : (target.textContent || '').trim();
            try {
                await navigator.clipboard.writeText(value);
                const original = btn.innerHTML;
                btn.innerHTML = '<i class="fa-solid fa-check"></i><span>Copied!</span>';
                btn.classList.add('text-success');
                setTimeout(() => {
                    btn.innerHTML = original;
                    btn.classList.remove('text-success');
                }, 1800);
            } catch {
                showToast('Could not copy to clipboard', 'error');
            }
        });
    }

    function initThemeButtons() {
        applyTheme(getTheme());
        document.addEventListener('click', function (e) {
            if (e.target.closest('[data-theme-toggle]')) {
                toggleTheme();
            }
        });
    }

    function init() {
        initThemeButtons();
        initSidebar();
        initCopyButtons();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    window.StreaklyUI = {
        getTheme,
        applyTheme,
        toggleTheme,
        getCsrfToken,
        getChartColors,
        showToast
    };
})();
