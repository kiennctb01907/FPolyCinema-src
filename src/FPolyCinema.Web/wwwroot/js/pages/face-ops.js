/* face-ops.js – chấm công khuôn mặt của rạp (UI A23) và khối khuôn mặt ở trang chấm công của nhân viên (UI P9-04).
   - [data-face-note]: hộp nhập lý do (từ chối lượt chờ duyệt, xóa mẫu); data-note-name là tên ô gửi lên (note hoặc reason).
   - [data-face-confirm]: hỏi lại bằng hộp xác nhận rồi gửi POST (thu hồi máy, rút lại đồng ý).
   - [data-face-photos]: mở ảnh lúc chấm và ảnh đối chiếu trong hộp; ảnh chỉ tải khi bấm (mỗi lần tải được ghi nhật ký).
   - [data-autosubmit]: đổi công tắc thì gửi form chứa nó (bật chấm trên điện thoại, UI A23-04).
   Form [data-api-form] do staff.js gửi. */
(function () {
  'use strict';
  const $ = (s, r = document) => r.querySelector(s);
  const show = (modal) => bootstrap.Modal.getOrCreateInstance(modal).show();

  document.addEventListener('change', (e) => {
    const t = e.target.closest('[data-autosubmit]');
    if (t && t.form) t.form.requestSubmit();
  });

  document.addEventListener('click', async (e) => {
    const n = e.target.closest('[data-face-note]');
    const noteModal = $('#face-note-modal');
    if (n && noteModal) {
      const form = $('form', noteModal);
      form.reset();
      ui.clearFieldErrors(form);
      form.setAttribute('action', n.dataset.faceNote);
      $('textarea', form).setAttribute('name', n.dataset.noteName || 'note');
      $('[data-note-title]', noteModal).textContent = n.dataset.noteTitle;
      $('[data-note-text]', noteModal).textContent = n.dataset.noteText;
      $('[data-note-submit]', noteModal).textContent = n.dataset.noteSubmit;
      show(noteModal);
      return;
    }
    const c = e.target.closest('[data-face-confirm]');
    if (c) {
      const ok = await ui.confirm({ title: c.dataset.confirmTitle, message: c.dataset.confirmText, confirmText: c.dataset.confirmOk, cancelText: 'Không', tone: 'danger' });
      if (!ok) return;
      try {
        const r = await ui.api(c.dataset.faceConfirm, { method: 'POST', body: {}, button: c });
        if (!r || r.url === 'reload') location.reload(); else location.href = r.url;
      } catch { /* ui.api đã báo */ }
      return;
    }
    const p = e.target.closest('[data-face-photos]');
    const photoModal = $('#face-photo-modal');
    if (p && photoModal) {
      $('[data-photo-title]', photoModal).textContent = p.dataset.title;
      [['[data-photo-punch]', p.dataset.punch], ['[data-photo-reference]', p.dataset.reference]].forEach(([sel, url]) => {
        const fig = $(sel, photoModal);
        fig.hidden = !url;
        const img = $('img', fig);
        img.removeAttribute('src');
        if (url) img.src = url + '?t=' + Date.now();
      });
      show(photoModal);
    }
  });
})();
