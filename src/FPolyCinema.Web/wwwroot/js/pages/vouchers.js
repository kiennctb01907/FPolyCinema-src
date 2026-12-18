/* vouchers.js – form voucher (UI A11-02): mã tự viết hoa; nút "Tạo mã ngẫu nhiên" sinh "KM" + 6 ký tự dễ đọc (máy chủ vẫn kiểm trùng khi lưu). */
(function () {
  'use strict';
  const form = document.querySelector('[data-voucher-form]');
  if (!form) return;
  const code = form.querySelector('[data-uppercase]');
  if (code) code.addEventListener('input', () => { const p = code.selectionStart; code.value = code.value.toUpperCase(); code.setSelectionRange(p, p); });
  const btn = form.querySelector('[data-random-code]');
  if (btn && code) {
    btn.addEventListener('click', () => {
      const alphabet = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789';
      const bytes = new Uint32Array(6);
      crypto.getRandomValues(bytes);
      code.value = 'KM' + Array.from(bytes, (b) => alphabet[b % alphabet.length]).join('');
      code.dispatchEvent(new Event('input', { bubbles: true }));
    });
  }
})();
