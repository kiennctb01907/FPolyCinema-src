/* people.js – trang một nghệ sĩ C13 (UI C13-03): tiểu sử thu gọn 6 dòng, nút "Xem thêm" chỉ hiện khi tiểu sử bị cắt. */
(function () {
  'use strict';
  document.querySelectorAll('[data-clamp-toggle]').forEach((btn) => {
    const box = document.getElementById(btn.dataset.clampToggle);
    if (!box) return;
    if (box.scrollHeight > box.clientHeight + 2) btn.hidden = false;
    btn.addEventListener('click', () => {
      const open = box.classList.toggle('is-clamped') === false;
      btn.setAttribute('aria-expanded', String(open));
      btn.textContent = open ? 'Thu gọn' : 'Xem thêm';
    });
  });
})();
