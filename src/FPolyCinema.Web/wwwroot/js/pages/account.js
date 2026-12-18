/* account.js – tài khoản C5: đánh dấu mọi thông báo đã đọc; mã 6 số dùng ví và điểm tại quầy tự đổi mỗi 60 giây (BUG-087). */
(function () {
  'use strict';
  const btn = document.querySelector('[data-read-all]');
  if (btn) {
    btn.addEventListener('click', async () => {
      try {
        await ui.api('/account/notifications/read', { method: 'POST', body: {}, button: btn });
        document.querySelectorAll('[data-notifications] .is-unread').forEach((li) => li.classList.remove('is-unread'));
        document.querySelectorAll('.page-tabs .count-pill').forEach((p) => p.remove());
        btn.remove();
        ui.toast.success('Đã đánh dấu mọi thông báo là đã đọc.');
      } catch { /* ui.api đã báo lỗi */ }
    });
  }

  // Mã xác nhận cho thu ngân: đếm ngược theo số giây máy chủ báo, hết giờ thì hỏi mã mới
  const box = document.querySelector('[data-paycode]');
  if (!box) return;
  const digits = box.querySelector('[data-paycode-digits]');
  const leftEl = box.querySelector('[data-paycode-left]');
  let left = Number(box.dataset.secondsLeft) || 60;
  let loading = false;
  async function refresh() {
    if (loading) return;
    loading = true;
    try {
      const d = await ui.api('/account/pay-code', { silent: true });
      digits.textContent = `${d.code.slice(0, 3)} ${d.code.slice(3)}`;
      left = d.secondsLeft;
    } catch { left = 5; /* thử lại sau ít giây */ }
    loading = false;
    leftEl.textContent = left;
  }
  setInterval(() => {
    left -= 1;
    if (left <= 0) { refresh(); return; }
    leftEl.textContent = left;
  }, 1000);
  // Quay lại tab sau một lúc thì lấy mã mới ngay
  document.addEventListener('visibilitychange', () => { if (!document.hidden) refresh(); });
})();
