// Bảng lương (UI A26), tham số lương (UI A27), phiếu lương (UI P14).
(() => {
  const $ = (s, r = document) => r.querySelector(s);

  // In phiếu lương (P14-02)
  document.addEventListener('click', (e) => { if (e.target.closest('[data-print]')) window.print(); });

  // Tính, tính lại, chốt bảng lương: lỗi chặn liệt kê đủ lý do ngay trên trang (A26-01)
  const errorsBox = $('[data-payroll-errors]');
  const showErrors = (reasons) => {
    if (!errorsBox) return;
    const ul = $('[data-payroll-error-list]', errorsBox);
    ul.replaceChildren(...reasons.map((r) => { const li = document.createElement('li'); li.textContent = r; return li; }));
    errorsBox.hidden = reasons.length === 0;
    if (reasons.length) errorsBox.scrollIntoView({ block: 'nearest' });
  };
  document.addEventListener('click', async (e) => {
    const b = e.target.closest('[data-payroll-action]');
    if (!b) return;
    if (b.dataset.confirmTitle) {
      const ok = await ui.confirm({ title: b.dataset.confirmTitle, message: b.dataset.confirmText, confirmText: b.dataset.confirmOk, cancelText: 'Để sau', tone: 'primary' });
      if (!ok) return;
    }
    showErrors([]);
    try {
      await ui.api(b.dataset.payrollAction, { method: 'POST', body: {}, button: b, silent: true });
      location.reload();
    } catch (err) {
      const reasons = err.details && Array.isArray(err.details.reasons) ? err.details.reasons : [err.message];
      showErrors(reasons);
    }
  });

  // Bấm dòng bảng lương: hộp chi tiết giống phiếu lương (A26-02)
  const slipModal = $('#slip-modal');
  const openSlip = async (url) => {
    const body = $('[data-slip-body]', slipModal);
    body.replaceChildren(Object.assign(document.createElement('p'), { className: 'text-muted mb-0', textContent: 'Đang tải…' }));
    bootstrap.Modal.getOrCreateInstance(slipModal).show();
    try {
      const res = await fetch(url, { headers: { 'X-Requested-With': 'XMLHttpRequest' }, credentials: 'same-origin' });
      if (!res.ok) throw new Error();
      body.innerHTML = await res.text();
    } catch {
      body.replaceChildren(Object.assign(document.createElement('p'), { className: 'text-danger-fg mb-0', textContent: 'Không tải được chi tiết. Bạn thử lại.' }));
    }
  };
  if (slipModal) {
    document.addEventListener('click', (e) => {
      const row = e.target.closest('[data-slip]');
      if (row && !e.target.closest('a, form')) openSlip(row.dataset.slip);
    });
  }

  // Số quyết định chỉ hiện với Bồi thường (A26-03)
  const syncKind = () => {
    const kind = $('[data-adjust-kind]');
    const field = $('[data-decision-field]');
    if (!kind || !field) return;
    field.hidden = kind.value !== 'DAMAGE';
  };
  document.addEventListener('change', (e) => { if (e.target.matches('[data-adjust-kind]')) syncKind(); });
  syncKind();

  // Gợi ý định dạng theo khóa tham số (A27-01)
  const hints = {
    PIT_BRACKETS: 'Biểu thuế: mức trên:tỷ lệ cách nhau bằng dấu chấm phẩy, bậc cuối *:tỷ lệ. Ví dụ 10000000:5;30000000:10;60000000:20;100000000:30;*:35',
    SI_RATE: 'Tỷ lệ phần trăm, dấu chấm thập phân. Ví dụ 8', HI_RATE: 'Tỷ lệ phần trăm. Ví dụ 1.5', UI_RATE: 'Tỷ lệ phần trăm. Ví dụ 1', FLAT_TAX_RATE: 'Tỷ lệ phần trăm. Ví dụ 10',
  };
  const syncHint = () => {
    const key = $('[data-param-key]');
    const hint = $('[data-param-hint]');
    if (!key || !hint) return;
    hint.textContent = hints[key.value] || 'Số tiền (đồng), số nguyên không dấu phân cách. Ví dụ 2340000';
  };
  document.addEventListener('change', (e) => { if (e.target.matches('[data-param-key]')) syncHint(); });
  syncHint();
})();
