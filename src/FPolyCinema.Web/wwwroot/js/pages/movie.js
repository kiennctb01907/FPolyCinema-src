/* movie.js – chi tiết phim C2:
   - nút "Nhắc tôi" của phim sắp chiếu (SPEC 3.15-11, UI C2-10): bấm để bật hoặc tắt nhắc khi phim mở bán;
   - khối đánh giá (SPEC 3.22-04..06, UI C2-11, C2-12): chọn sao bằng chuột hoặc bàn phím kèm nhãn "Rất tệ" … "Tuyệt vời", bộ đếm ký tự,
     gửi hoặc sửa đánh giá bằng ui.api (lỗi hiện dưới từng ô), "Sửa" mở form điền sẵn, "Xóa" hỏi lại bằng hộp xác nhận, "Xem thêm" tải thêm 10 nhận xét;
   - trailer YouTube trong hộp thoại (SPEC 3.23-22): gắn iframe khi mở, gỡ khi đóng để dừng phát;
   - đếm ngược tới khởi chiếu hoặc suất chiếu sớm (SPEC 3.23-23): mốc do server đưa, đếm theo ui.now(), hết giờ thì tải lại trang. */
(function () {
  'use strict';
  const btn = document.querySelector('[data-remind-url]');
  if (btn) {
    btn.addEventListener('click', async () => {
      try {
        const d = await ui.api(btn.dataset.remindUrl, { method: 'POST', body: {}, button: btn });
        btn.dataset.reminded = d.reminded ? '1' : '0';
        btn.setAttribute('aria-pressed', d.reminded ? 'true' : 'false');
        btn.querySelector('[data-remind-label]').textContent = d.reminded ? 'Đã bật nhắc' : 'Nhắc tôi';
        const icon = btn.querySelector('.bi');
        icon.classList.toggle('bi-bell-fill', d.reminded);
        icon.classList.toggle('bi-bell', !d.reminded);
        ui.toast.success(d.reminded ? 'Đã bật nhắc. Bạn sẽ nhận thông báo và email khi phim mở bán vé.' : 'Đã tắt nhắc phim này.');
      } catch { /* ui.api đã báo lỗi */ }
    });
  }

  const LABELS = ['Chọn số sao', 'Rất tệ', 'Chưa hay', 'Tạm được', 'Hay', 'Tuyệt vời'];
  // Tải lại trang tại khối đánh giá; thông báo thành công do server đặt sẵn (hiện sau khi tải lại)
  const reloadAtReviews = () => { history.replaceState(null, '', location.pathname + location.search + '#danh-gia'); location.reload(); };

  // ------------------------------------------------------------ chọn sao: tô các sao tới mức đang chọn (hoặc đang rê chuột)
  document.querySelectorAll('[data-star-input]').forEach((box) => {
    const radios = Array.from(box.querySelectorAll('input[type="radio"]'));
    const labels = Array.from(box.querySelectorAll('label'));
    const text = box.querySelector('[data-star-text]');
    const paint = (n) => labels.forEach((l, i) => l.classList.toggle('is-on', i < n));
    const current = () => Number(radios.find((r) => r.checked)?.value || 0);
    const show = (n) => { paint(n); if (text) text.textContent = LABELS[n]; };
    radios.forEach((r) => r.addEventListener('change', () => show(current())));
    labels.forEach((l, i) => {
      l.addEventListener('mouseenter', () => show(i + 1));
      l.addEventListener('mouseleave', () => show(current()));
    });
    show(current());
  });

  // ------------------------------------------------------------ bộ đếm ký tự /1000
  document.querySelectorAll('[data-review-content]').forEach((ta) => {
    const out = ta.form.querySelector('[data-review-count]');
    const sync = () => { if (out) out.textContent = String(ta.value.length); };
    ta.addEventListener('input', sync);
    sync();
  });

  // ------------------------------------------------------------ gửi hoặc sửa đánh giá
  const clearSlots = (form) => form.querySelectorAll('[data-valmsg-for]').forEach((s) => { s.textContent = ''; });
  document.querySelectorAll('[data-review-form]').forEach((form) => {
    form.addEventListener('submit', async (e) => {
      e.preventDefault();
      clearSlots(form);
      const submit = form.querySelector('button[type="submit"]');
      try {
        await ui.api(form.action, { method: 'POST', body: new FormData(form), form, button: submit });
        reloadAtReviews();
      } catch (err) {
        // Không đủ điều kiện (REVIEW_NOT_ALLOWED) hoặc lỗi khác: ui.api đã báo bằng toast; lỗi theo ô đã hiện dưới ô
        if (err && err.details && err.details.Rating) form.querySelector('input[name="Rating"]')?.focus();
      }
    });
  });

  // ------------------------------------------------------------ "Sửa" mở form điền sẵn, "Hủy" quay lại
  const view = document.querySelector('[data-review-view]');
  const editForm = document.querySelector('[data-review-form][hidden]');
  document.querySelector('[data-review-edit]')?.addEventListener('click', () => {
    if (!view || !editForm) return;
    view.hidden = true;
    editForm.hidden = false;
    (editForm.querySelector('input[name="Rating"]:checked') || editForm.querySelector('input[name="Rating"]'))?.focus();
  });
  editForm?.querySelector('[data-review-cancel]')?.addEventListener('click', () => {
    editForm.hidden = true;
    clearSlots(editForm);
    ui.clearFieldErrors(editForm);
    if (view) { view.hidden = false; view.querySelector('[data-review-edit]')?.focus(); }
  });

  // ------------------------------------------------------------ xóa đánh giá của mình (hỏi lại)
  const del = document.querySelector('[data-review-delete]');
  del?.addEventListener('click', async () => {
    const ok = await ui.confirm({ title: 'Xóa đánh giá của bạn?', message: 'Điểm và nhận xét của bạn cho phim này sẽ bị xóa. Bạn có thể đánh giá lại sau.', confirmText: 'Xóa', tone: 'danger' });
    if (!ok) return;
    try {
      await ui.api(del.dataset.reviewDelete, { method: 'POST', body: {}, button: del });
      reloadAtReviews();
    } catch { /* ui.api đã báo lỗi */ }
  });

  // ------------------------------------------------------------ "Xem thêm" tải thêm 10 nhận xét
  const list = document.querySelector('[data-review-list]');
  list?.addEventListener('click', async (e) => {
    const more = e.target.closest('[data-review-more]');
    if (!more) return;
    const li = more.closest('li');
    ui.busy(more, true);
    try {
      const res = await fetch(more.dataset.reviewMore, { headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'text/html' }, credentials: 'same-origin' });
      if (!res.ok) throw new Error(String(res.status));
      li.insertAdjacentHTML('afterend', await res.text());
      li.remove();
      list.querySelector('[data-review-more]')?.focus();
    } catch {
      ui.busy(more, false);
      ui.toast.error('Chưa tải được thêm nhận xét. Bạn thử lại sau.');
    }
  });

  // ------------------------------------------------------------ trailer trong hộp thoại (UI C2-14)
  const trailerBtn = document.querySelector("[data-trailer]");
  const trailerHost = document.getElementById("trailer-modal");
  if (trailerBtn && trailerHost && window.bootstrap) {
    const frame = trailerHost.querySelector("[data-trailer-frame]");
    const modal = bootstrap.Modal.getOrCreateInstance(trailerHost);
    trailerBtn.addEventListener("click", () => { frame.src = trailerBtn.dataset.trailer; modal.show(); });
    trailerHost.addEventListener("hidden.bs.modal", () => { frame.removeAttribute("src"); trailerBtn.focus(); });
  }

  // ------------------------------------------------------------ đếm ngược (UI C2-15)
  const cd = document.querySelector("[data-release-countdown]");
  if (cd) {
    const [d, t] = cd.dataset.releaseCountdown.split("T");
    const [y, mo, da] = d.split("-").map(Number);
    const [hh, mi, ss] = t.split(":").map(Number);
    const end = new Date(y, mo - 1, da, hh, mi, ss || 0).getTime();
    const cell = (k) => cd.querySelector("[data-cd=\"" + k + "\"]");
    let timer = 0;
    const tick = () => {
      const left = Math.max(0, Math.floor((end - ui.now()) / 1000));
      cell("d").textContent = String(Math.floor(left / 86400));
      cell("h").textContent = String(Math.floor((left % 86400) / 3600)).padStart(2, "0");
      cell("m").textContent = String(Math.floor((left % 3600) / 60)).padStart(2, "0");
      if (left === 0) { clearInterval(timer); location.reload(); }
    };
    tick();
    timer = setInterval(tick, 1000);
  }
})();
