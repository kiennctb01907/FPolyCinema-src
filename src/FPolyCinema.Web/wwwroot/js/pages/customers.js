/* customers.js – hồ sơ khách hàng (UI A12-02): khóa hoặc mở tài khoản kèm lý do (SPEC 3.15-07). Lý do sai thì báo ngay dưới ô. */
(function () {
  'use strict';
  const box = document.querySelector('[data-customer-lock]');
  if (!box) return;
  const modal = document.getElementById('customer-lock');
  const form = modal.querySelector('[data-lock-form]');
  const reason = form.querySelector('#lock-reason');
  box.querySelector('[data-lock-open]').addEventListener('click', () => {
    reason.value = '';
    ui.clearFieldErrors(form);
    bootstrap.Modal.getOrCreateInstance(modal).show();
    setTimeout(() => reason.focus(), 300);
  });
  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    const wantActive = box.dataset.active !== '1';
    try {
      await ui.api(box.dataset.url, { method: 'POST', body: { active: wantActive, reason: reason.value.trim() }, form, button: form.querySelector('[data-lock-submit]') });
      bootstrap.Modal.getOrCreateInstance(modal).hide();
      ui.toast.success(wantActive ? 'Đã mở khóa tài khoản' : 'Đã khóa tài khoản');
      setTimeout(() => location.reload(), 600);
    } catch { /* ui.api đã báo lỗi và hiện lỗi dưới ô lý do */ }
  });
})();
