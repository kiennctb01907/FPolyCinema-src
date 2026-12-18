/* cash.js – thu chi tiền mặt (P8) và chốt sổ ngày (A15).
   - Form [data-pin-form]: gửi lần đầu không có PIN; dữ liệu sai thì báo dưới ô; đúng thì máy chủ trả APPROVAL_REQUIRED, lúc đó mới mở bàn phím PIN
     rồi gửi lại. Nhờ vậy nhập sai dữ liệu không tốn lượt thử PIN (SPEC 3.16-02).
   - Ô [data-amount]: số tiền có dấu chấm hàng nghìn; data-amount="signed" cho nhập số âm; để trống khác với 0.
   - [data-reconcile]: tính chênh lệch ngay khi nhập số thực nhận. */
(function () {
  'use strict';
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
  const nf = new Intl.NumberFormat('vi-VN');
  const money = (n) => nf.format(Math.abs(n)) + ' ₫';
  const signed = (n) => (n > 0 ? '+' : n < 0 ? '−' : '') + money(n);

  /** Giá trị gửi lên máy chủ: "" khi để trống, "-" không kèm số cũng coi là trống. */
  function raw(input) {
    const digits = input.value.replace(/\D/g, '');
    if (!digits) return '';
    const n = Number(digits);
    return String(input.dataset.amount === 'signed' && /^\s*[-−]/.test(input.value) && n !== 0 ? -n : n);
  }

  function format(input) {
    const negative = input.dataset.amount === 'signed' && /^\s*[-−]/.test(input.value);
    const digits = input.value.replace(/\D/g, '').slice(0, 12);
    input.value = (negative ? '−' : '') + (digits ? nf.format(Number(digits)) : '');
  }

  function dataOf(form) {
    const data = Object.fromEntries(new FormData(form).entries());
    $$('[data-amount]', form).forEach((i) => { data[i.name] = raw(i); });
    return data;
  }

  // ---------------------------------------------------------------- form cần PIN của quản lý khác
  async function submitWithPin(form, button) {
    const data = dataOf(form);
    const url = form.getAttribute('action');
    ui.clearFieldErrors(form);
    const done = (r) => { location.href = r.url; };
    const failed = (err) => {
      if (err.code === 'VALIDATION_FAILED' && err.details) ui.showFieldErrors(form, err.details);
      ui.toast.error(err.message);
    };
    try {
      done(await ui.api(url, { method: 'POST', body: data, button, silent: true }));
      return;
    } catch (err) {
      if (err.code !== 'APPROVAL_REQUIRED') { failed(err); return; }
    }

    // Form nằm trong hộp thoại thì đóng hẳn hộp trước khi mở bàn phím PIN (tránh hai lớp nền chồng nhau)
    const modal = form.closest('.modal');
    if (modal) await new Promise((resolve) => { modal.addEventListener('hidden.bs.modal', resolve, { once: true }); bootstrap.Modal.getOrCreateInstance(modal).hide(); });
    const approver = $('[name="approverId"]', form)?.selectedOptions[0]?.textContent || '';
    let result = null, error = null;
    const pin = await ui.pin({
      title: form.dataset.pinTitle,
      message: form.dataset.pinNote ? approver + '. ' + form.dataset.pinNote : approver,
      verify: async (value) => {
        try {
          result = await ui.api(url, { method: 'POST', body: { ...data, pin: value }, silent: true });
        } catch (err) {
          if (err.code === 'PIN_INVALID') return { message: err.message };
          if (err.code === 'PIN_LOCKED') return { message: err.message, locked: true };
          error = err;
        }
        return true;
      },
    });
    if (pin && result) { done(result); return; }
    if (modal) bootstrap.Modal.getOrCreateInstance(modal).show();
    if (error) failed(error);
  }

  document.addEventListener('submit', (e) => {
    const form = e.target.closest('[data-pin-form]');
    if (!form) return;
    e.preventDefault();
    if (form.dataset.sending) return;
    form.dataset.sending = '1';
    submitWithPin(form, e.submitter).finally(() => { delete form.dataset.sending; });
  });

  // ---------------------------------------------------------------- ô số tiền, chênh lệch
  function syncDiff(row) {
    const input = $('[data-amount]', row), out = $('[data-diff]', row);
    if (!input || !out) return;
    const value = raw(input);
    const diff = value === '' ? null : Number(value) - Number(row.dataset.expected);
    out.textContent = diff === null ? '–' : signed(diff);
    out.classList.toggle('text-danger-fg', !!diff);
    out.classList.toggle('text-success-fg', diff === 0);
  }
  document.addEventListener('input', (e) => {
    if (!e.target.matches('[data-amount]')) return;
    format(e.target);
    const row = e.target.closest('[data-expected]');
    if (row) syncDiff(row);
  });
  // Trình duyệt có thể điền lại ô khi quay lại trang
  $$('[data-reconcile] [data-expected]').forEach(syncDiff);

  // ---------------------------------------------------------------- thu chi: mã niêm phong chỉ dùng khi rút về két; hủy phiếu
  const type = $('[data-cash-type]');
  if (type) {
    const seal = $('[data-cash-seal]');
    const syncSeal = () => {
      seal.hidden = type.value !== 'SAFE_DROP';
      $('input', seal).disabled = seal.hidden;
    };
    type.addEventListener('change', syncSeal);
    syncSeal();
  }
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-void-movement]');
    if (b) {
      const modal = $('#void-movement'), form = $('form', modal);
      form.reset();
      ui.clearFieldErrors(form);
      form.setAttribute('action', '/pos/cash/' + b.dataset.voidMovement + '/void');
      $('[data-void-label]', modal).textContent = b.dataset.label;
      bootstrap.Modal.getOrCreateInstance(modal).show();
      return;
    }
    if (e.target.closest('[data-print]')) window.print();
  });
})();
