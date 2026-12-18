/* FPolyCinema – giữ nguyên vị trí cuộn của màn hình quản lý khi bấm một chức năng (gửi form, bấm liên kết) mà trang
   tải lại cùng đường dẫn. Lưu vị trí trước khi rời trang; trang kế tiếp nếu cùng đường dẫn thì cuộn lại đúng chỗ.
   Sang trang khác đường dẫn thì vẫn bắt đầu từ đầu trang như bình thường. */
(() => {
  'use strict';

  const KEY = 'fpc.keepScroll';
  const SIDE_KEY = 'fpc.sidebarScroll';

  // Thanh menu bên trái: lưu vị trí cuộn khi bấm một mục (sang trang khác) và cuộn lại đúng chỗ ở trang kế tiếp.
  const side = document.querySelector('#admin-sidebar .sidebar-body');
  if (side) {
    const restoreSide = () => {
      try {
        const y = parseInt(sessionStorage.getItem(SIDE_KEY) || '', 10);
        if (y > 0) side.scrollTop = y;
      } catch (e) { /* bỏ qua */ }
    };
    restoreSide();
    window.addEventListener('load', restoreSide);
    setTimeout(restoreSide, 250);
    const saveSide = () => {
      try { sessionStorage.setItem(SIDE_KEY, String(Math.round(side.scrollTop))); } catch (e) { /* bỏ qua */ }
    };
    side.addEventListener('scroll', saveSide, { passive: true });
    side.addEventListener('click', saveSide);
    window.addEventListener('pagehide', saveSide);
  }

  const main = document.getElementById('main');
  if (!main) return;

  const save = () => {
    try {
      sessionStorage.setItem(KEY, JSON.stringify({ path: location.pathname, y: Math.round(window.scrollY) }));
    } catch (e) { /* sessionStorage bị chặn thì bỏ qua, trang vẫn chạy bình thường */ }
  };

  // Khôi phục (một lần) nếu trang vừa tải có cùng đường dẫn với trang đã lưu.
  let target = null;
  try {
    const raw = sessionStorage.getItem(KEY);
    sessionStorage.removeItem(KEY);
    const s = raw ? JSON.parse(raw) : null;
    if (s && s.path === location.pathname && s.y > 0) target = s.y;
  } catch (e) { target = null; }

  if (target !== null) {
    if ('scrollRestoration' in history) history.scrollRestoration = 'manual';
    const go = () => window.scrollTo({ top: target, left: 0, behavior: 'instant' });
    go();
    document.addEventListener('DOMContentLoaded', go);
    window.addEventListener('load', go);
    // Biểu đồ, ảnh tải muộn làm trang dài ra: thử lại một lần ngắn sau đó.
    setTimeout(go, 250);
  }

  main.addEventListener('submit', (e) => {
    if (e.defaultPrevented) return;
    const form = e.target;
    if (form && form.target && form.target !== '_self') return;
    save();
  });

  main.addEventListener('click', (e) => {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    const a = e.target.closest && e.target.closest('a[href]');
    if (!a || (a.target && a.target !== '_self') || a.hasAttribute('download')) return;
    const href = a.getAttribute('href');
    if (!href || href.startsWith('#') || /^(javascript|mailto|tel):/i.test(href)) return;
    save();
  });
})();
