/* reviews-admin.js – kiểm duyệt đánh giá A24 (SPEC 3.22-07): "Ẩn" mở hộp nhập lý do (lỗi hiện dưới ô), "Hiện lại" hỏi lại bằng hộp xác nhận,
   "Xem đủ" mở hết nhận xét đang bị cắt 2 dòng; nút chỉ hiện khi đoạn văn thật sự tràn (đo lại khi bảng tải lại và khi đổi cỡ cửa sổ).
   Bảng nằm trong vùng tải lại nên bắt sự kiện ở document. */
(function () {
  'use strict';
  const modal = document.getElementById('review-hide');
  const form = modal?.querySelector('[data-review-hide-form]');
  const reason = form?.querySelector('#hide-reason');
  const summary = form?.querySelector('[data-review-hide-summary]');

  // Hiện "Xem đủ" khi nhận xét bị cắt ở 2 dòng; đang mở rộng thì giữ nút "Thu gọn"
  const syncExpand = () => document.querySelectorAll('[data-review-expand]').forEach((b) => {
    if (b.getAttribute('aria-expanded') === 'true') { b.hidden = false; return; }
    const text = b.parentElement.querySelector('[data-review-text]');
    b.hidden = !text || text.scrollHeight <= text.clientHeight + 1;
  });
  syncExpand();
  // Font web tải xong làm chữ đổi độ rộng nên đo lại
  document.fonts?.ready.then(syncExpand);
  window.addEventListener('load', syncExpand);
  let resizeTimer;
  window.addEventListener('resize', () => { clearTimeout(resizeTimer); resizeTimer = setTimeout(syncExpand, 150); });
  const content = document.querySelector('[data-region-content]');
  if (content) new MutationObserver(syncExpand).observe(content, { childList: true });

  document.addEventListener('click', async (e) => {
    const hide = e.target.closest('[data-review-hide]');
    if (hide && form) {
      form.setAttribute('action', hide.dataset.reviewHide);
      reason.value = '';
      ui.clearFieldErrors(form);
      summary.textContent = 'Đánh giá ' + hide.dataset.name + '.';
      bootstrap.Modal.getOrCreateInstance(modal).show();
      setTimeout(() => reason.focus(), 300);
      return;
    }
    const unhide = e.target.closest('[data-review-unhide]');
    if (unhide) {
      const ok = await ui.confirm({ title: 'Hiện lại đánh giá?', message: 'Đánh giá ' + unhide.dataset.name + ' sẽ hiện lại trên trang phim và được tính vào điểm.', confirmText: 'Hiện lại', tone: 'primary' });
      if (!ok) return;
      try {
        await ui.api(unhide.dataset.reviewUnhide, { method: 'POST', body: {}, button: unhide });
        location.reload();
      } catch { /* ui.api đã báo lỗi */ }
      return;
    }
    const expand = e.target.closest('[data-review-expand]');
    if (expand) {
      const text = expand.parentElement.querySelector('[data-review-text]');
      const open = expand.getAttribute('aria-expanded') !== 'true';
      text.classList.toggle('text-clamp-2', !open);
      expand.setAttribute('aria-expanded', open ? 'true' : 'false');
      expand.textContent = open ? 'Thu gọn' : 'Xem đủ';
    }
  });

  form?.addEventListener('submit', async (e) => {
    e.preventDefault();
    try {
      await ui.api(form.getAttribute('action'), { method: 'POST', body: { reason: reason.value.trim() }, form, button: form.querySelector('button[type="submit"]') });
      bootstrap.Modal.getOrCreateInstance(modal).hide();
      location.reload();
    } catch { /* lỗi lý do hiện dưới ô; lỗi khác ui.api đã báo */ }
  });
})();
