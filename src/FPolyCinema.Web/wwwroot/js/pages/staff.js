/* staff.js – chấm công và bảng công (P9, SPEC 3.21), nghỉ phép (P10, A21), đổi ca (P11, A22), lịch làm việc (A16), chấm công của rạp (A17), kiểm tra mở và đóng rạp (A18), hồ sơ lao động (A20).
   - form[data-api-form]: gửi bằng ui.api; lỗi theo ô hiện dưới ô, danh sách lý do (details.reasons) hiện trong [data-form-reasons];
     thành công thì máy chủ trả { url } ("reload" là tải lại trang). Form có data-geo (chấm trên điện thoại, UI P9-11) xin vị trí trước,
     hiện "Đang lấy vị trí…" trong [data-geo-status] rồi gửi kèm lat, lng, accuracy; máy chủ báo lý do (xa rạp, sai số) trong [data-form-reasons].
   - Hộp thêm, sửa ca và hộp sửa, thêm lượt chấm công dùng chung một form, đổi action theo nút đã bấm. */
(function () {
  'use strict';
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));

  function showReasons(form, reasons) {
    const box = $('[data-form-reasons]', form);
    if (!box) return;
    const ul = $('ul', box);
    ul.replaceChildren(...(reasons || []).map((r) => { const li = document.createElement('li'); li.textContent = r; return li; }));
    box.hidden = !reasons || reasons.length === 0;
  }

  /** Vị trí hiện tại của điện thoại { lat, lng, accuracy }; bị từ chối, không có định vị hoặc quá 15 giây thì null (máy chủ báo lý do). */
  function locate() {
    return new Promise((resolve) => {
      if (!navigator.geolocation) { resolve(null); return; }
      navigator.geolocation.getCurrentPosition(
        (p) => resolve({ lat: p.coords.latitude, lng: p.coords.longitude, accuracy: p.coords.accuracy }),
        () => resolve(null),
        { enableHighAccuracy: true, timeout: 15000, maximumAge: 0 });
    });
  }
  window.staffLocate = locate;

  document.addEventListener('submit', async (e) => {
    const form = e.target.closest('form[data-api-form]');
    if (!form) return;
    e.preventDefault();
    if (form.dataset.sending) return;
    form.dataset.sending = '1';
    showReasons(form, null);
    const button = e.submitter || $('button[type=submit]', form);
    const body = new FormData(form);
    const geoStatus = $('[data-geo-status]', form);
    try {
      if (form.dataset.geo) {
        ui.busy(button, true);
        if (geoStatus) { geoStatus.textContent = 'Đang lấy vị trí…'; geoStatus.hidden = false; }
        const pos = await locate();
        ui.busy(button, false);
        if (geoStatus) geoStatus.hidden = true;
        if (pos) { body.append('lat', pos.lat); body.append('lng', pos.lng); body.append('accuracy', pos.accuracy); }
      }
      const r = await ui.api(form.getAttribute('action'), { method: 'POST', body, form, button, silent: true });
      if (!r || r.url === 'reload') location.reload(); else location.href = r.url;
    } catch (err) {
      // Máy chủ báo cần đồng ý làm thêm: hiện ô tích (lỗi đã hiện dưới ô)
      const consent = $('[data-consent-box]', form);
      if (consent && err.details && err.details.overtimeConsent) { consent.hidden = false; return; }
      // Form có khung lý do thì liệt kê ở đó; lỗi theo ô đã hiện dưới ô; lỗi khác báo bằng thông báo nổi
      if (err.details && Array.isArray(err.details.reasons) && $('[data-form-reasons]', form)) showReasons(form, err.details.reasons);
      else ui.toast.error(err.message);
    } finally {
      delete form.dataset.sending;
    }
  });

  const show = (modal) => bootstrap.Modal.getOrCreateInstance(modal).show();
  const set = (form, name, value) => { const el = form.querySelector(`[name="${name}"]`); if (el) { el.value = value ?? ''; el.dispatchEvent(new Event('change', { bubbles: true })); } };

  // ---------------------------------------------------------------- lịch làm việc (A16)
  const shiftModal = $('#shift-modal');
  document.addEventListener('click', async (e) => {
    const add = e.target.closest('[data-shift-new]');
    const edit = e.target.closest('[data-shift-edit]');
    const del = e.target.closest('[data-shift-delete]');
    if (!shiftModal && (add || edit)) return;
    if (add || edit) {
      const b = add || edit;
      if (edit && b.dataset.editable !== '1') { ui.toast.info('Ca này đã bắt đầu, đã qua hoặc đã có chấm công nên chỉ xem.'); return; }
      const form = $('form', shiftModal);
      form.reset();
      ui.clearFieldErrors(form);
      showReasons(form, null);
      set(form, 'id', edit ? b.dataset.shiftEdit : '');
      if (b.dataset.user) set(form, 'userId', b.dataset.user);
      if (b.dataset.position) set(form, 'position', b.dataset.position);
      set(form, 'date', b.dataset.date);
      set(form, 'startTime', b.dataset.start || '08:00');
      set(form, 'endTime', b.dataset.end || '16:00');
      $('[data-shift-title]', shiftModal).textContent = edit ? 'Sửa ca' : 'Thêm ca';
      $('[data-shift-delete]', shiftModal).hidden = !edit;
      previewOvertime(form);
      show(shiftModal);
      return;
    }
    if (del) {
      const form = del.closest('form');
      const id = form.querySelector('[name="id"]').value;
      await new Promise((resolve) => { shiftModal.addEventListener('hidden.bs.modal', resolve, { once: true }); bootstrap.Modal.getOrCreateInstance(shiftModal).hide(); });
      const ok = await ui.confirm({ title: 'Xóa ca này?', message: 'Ca chưa bắt đầu và chưa có chấm công nên xóa được. Thao tác được ghi vào nhật ký.', confirmText: 'Xóa ca', cancelText: 'Không xóa', tone: 'danger' });
      if (!ok) return;
      try {
        const r = await ui.api(`/admin/work-shifts/${id}/delete`, { method: 'POST', body: {} });
        location.href = r.url;
      } catch { /* ui.api đã báo */ }
    }
  });

  // Báo trước giờ làm thêm của ca đang nhập (UI A16-06): hỏi máy chủ mỗi khi đổi người, ngày hoặc giờ
  let previewTimer = 0;
  async function previewOvertime(form) {
    const box = $('[data-shift-overtime]', form);
    if (!box) return;
    const p = new URLSearchParams();
    ['id', 'cinemaId', 'userId', 'position', 'date', 'startTime', 'endTime'].forEach((n) => p.set(n, form.querySelector(`[name="${n}"]`)?.value || ''));
    try {
      const r = await ui.api('/admin/work-shifts/overtime-preview?' + p.toString(), { method: 'GET', silent: true });
      box.hidden = !r || !r.minutes;
      if (r && r.minutes) $('[data-shift-overtime-text]', box).textContent = r.text;
    } catch { box.hidden = true; }
  }
  document.addEventListener('change', (e) => {
    const form = shiftModal && e.target.closest('#shift-modal form');
    if (!form || !e.target.matches('[name="userId"], [name="date"], [name="startTime"], [name="endTime"]')) return;
    clearTimeout(previewTimer);
    previewTimer = setTimeout(() => previewOvertime(form), 150);
  });

  // ---------------------------------------------------------------- chấm công của rạp (A17)
  const attModal = $('#attendance-modal');
  document.addEventListener('click', (e) => {
    const add = e.target.closest('[data-attendance-add]');
    const adj = e.target.closest('[data-adjust]');
    if (!attModal || !(add || adj)) return;
    const form = $('form', attModal);
    form.reset();
    ui.clearFieldErrors(form);
    const user = $('[data-attendance-user]', attModal);
    user.hidden = !!adj;
    $('select', user).disabled = !!adj;
    form.setAttribute('action', adj ? `/ops/attendance/${adj.dataset.adjust}/adjust` : '/ops/attendance/add');
    $('[data-attendance-title]', attModal).textContent = adj ? `Sửa chấm công · ${adj.dataset.name}` : 'Thêm lượt chấm công';
    set(form, 'clockInAt', adj ? adj.dataset.in : '');
    set(form, 'clockOutAt', adj ? adj.dataset.out : '');
    show(attModal);
  });

  // ---------------------------------------------------------------- nghỉ phép (P10, A21) và hồ sơ lao động (A20)
  // Ghi chú của loại nghỉ đổi theo loại đang chọn
  document.addEventListener('change', (e) => {
    const sel = e.target.closest('[data-leave-type]');
    if (!sel) return;
    const hint = sel.closest('form').querySelector('[data-leave-hint]');
    if (hint) hint.textContent = sel.selectedOptions[0]?.dataset.hint || '';
  });

  // Nút gửi POST sau khi hỏi lại bằng hộp xác nhận: hủy đơn của chính mình, xóa bản hồ sơ, xóa mức lương tối thiểu
  async function confirmPost(url, o) {
    const ok = await ui.confirm(o);
    if (!ok) return;
    try {
      const r = await ui.api(url, { method: 'POST', body: {} });
      if (!r || r.url === 'reload') location.reload(); else location.href = r.url;
    } catch { /* ui.api đã báo */ }
  }
  document.addEventListener('click', (e) => {
    const c = e.target.closest('[data-leave-cancel]');
    if (c) {
      confirmPost(c.dataset.leaveCancel, { title: 'Hủy đơn nghỉ này?', message: c.dataset.leaveText + '. Số ngày phép năm của đơn được trả lại.', confirmText: 'Hủy đơn', cancelText: 'Giữ đơn', tone: 'danger' });
      return;
    }
    const d = e.target.closest('[data-confirm-post]');
    if (d) {
      confirmPost(d.dataset.confirmPost, { title: d.dataset.confirmTitle, message: d.dataset.confirmText, confirmText: d.dataset.confirmOk, cancelText: 'Không xóa', tone: 'danger' });
      return;
    }
    // Hộp nhập lý do: từ chối đơn, quản lý hủy đơn đã duyệt
    const n = e.target.closest('[data-leave-note]');
    const noteModal = $('#leave-note-modal');
    if (n && noteModal) {
      const form = $('form', noteModal);
      form.reset();
      ui.clearFieldErrors(form);
      form.setAttribute('action', n.dataset.leaveNote);
      $('[data-note-title]', noteModal).textContent = n.dataset.noteTitle;
      $('[data-note-text]', noteModal).textContent = n.dataset.noteText;
      $('[data-note-submit]', noteModal).textContent = n.dataset.noteSubmit;
      show(noteModal);
      return;
    }
    // Hộp ghi đơn thay và điều chỉnh phép
    const m = e.target.closest('[data-leave-modal]');
    const target = m && $(m.dataset.leaveModal);
    if (target) {
      const form = $('form', target);
      form.reset();
      ui.clearFieldErrors(form);
      showReasons(form, null);
      $('[data-leave-type]', form)?.dispatchEvent(new Event('change', { bubbles: true }));
      show(target);
    }
  });

  // ---------------------------------------------------------------- đổi ca (P11, A22)
  const swapHelp = {
    GIVE: 'Người nhận làm ca này thay bạn; bạn không nhận lại ca nào.',
    SWAP: 'Hai người đổi ca cho nhau: bạn nhận lại một ca của người đó.',
    OPEN: 'Đồng nghiệp phù hợp nào của rạp cũng nhận được; người nhận đầu tiên chuyển yêu cầu sang chờ duyệt.',
  };
  function syncSwapForm(form) {
    const kind = $('[data-swap-kind]', form).value;
    $('[data-swap-kind-help]', form).textContent = swapHelp[kind] || '';
    $('[data-swap-target-group]', form).hidden = kind === 'OPEN';
    $('[data-swap-target-shift-group]', form).hidden = kind !== 'SWAP';
    // Ca của người nhận: chỉ ca của người đang chọn
    const user = $('[data-swap-target]', form).value;
    const select = $('[data-swap-target-shift]', form);
    let any = false;
    $$('option[data-user]', select).forEach((o) => { const mine = o.dataset.user === user; o.hidden = !mine; o.disabled = !mine; any = any || mine; });
    if (select.selectedOptions[0]?.disabled) select.value = '';
    $('[data-swap-no-shift]', form).hidden = !user || any;
  }
  document.addEventListener('change', (e) => {
    if (e.target.matches('[data-swap-kind], [data-swap-target]')) syncSwapForm(e.target.closest('form'));
  });
  document.addEventListener('click', (e) => {
    const n = e.target.closest('[data-swap-new]');
    const modal = $('#swap-modal');
    if (n && modal) {
      const form = $('form', modal);
      form.reset();
      ui.clearFieldErrors(form);
      showReasons(form, null);
      $('[data-consent-box]', form).hidden = true;
      set(form, 'shiftId', n.dataset.swapNew);
      $('[data-swap-shift-text]', form).textContent = n.dataset.swapShift;
      syncSwapForm(form);
      show(modal);
      return;
    }
    const c = e.target.closest('[data-swap-cancel]');
    if (c) confirmPost(c.dataset.swapCancel, { title: 'Hủy yêu cầu đổi ca?', message: c.dataset.swapText + '. Lịch giữ nguyên như hiện tại.', confirmText: 'Hủy yêu cầu', cancelText: 'Giữ yêu cầu', tone: 'danger' });
  });

  // ---------------------------------------------------------------- đồng ý làm thêm (P9-09, SPEC 3.24-02)
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-overtime-decline]');
    const modal = $('#overtime-decline-modal');
    if (!b || !modal) return;
    const form = $('form', modal);
    form.reset();
    ui.clearFieldErrors(form);
    form.setAttribute('action', b.dataset.overtimeDecline);
    $('[data-ot-decline-text]', modal).textContent = `Ca ${b.dataset.shiftText}. Quản lý sẽ thấy câu trả lời và lý do của bạn để sửa ca hoặc xếp người khác.`;
    show(modal);
  });

  // ---------------------------------------------------------------- bảng công (P9-06..08, A17-05..07, SPEC 3.21)
  document.addEventListener('click', (e) => {
    // Nhân viên: đề nghị sửa một lượt hoặc báo thiếu lượt cho ca vắng
    const c = e.target.closest('[data-correct]');
    const correctModal = $('#correction-modal');
    if (c && correctModal) {
      const form = $('form', correctModal);
      form.reset();
      ui.clearFieldErrors(form);
      const shift = c.dataset.kind === 'shift';
      set(form, 'attendanceId', shift ? '' : c.dataset.correct);
      set(form, 'workShiftId', shift ? c.dataset.correct : '');
      set(form, 'clockInAt', c.dataset.in);
      set(form, 'clockOutAt', c.dataset.out);
      $('[data-correct-title]', correctModal).textContent = shift ? 'Báo thiếu lượt chấm công' : 'Đề nghị sửa giờ';
      show(correctModal);
      return;
    }
    // Quản lý: duyệt số phút làm thêm của một lượt
    const x = e.target.closest('[data-extra]');
    const extraModal = $('#extra-modal');
    if (x && extraModal) {
      const form = $('form', extraModal);
      form.reset();
      ui.clearFieldErrors(form);
      form.setAttribute('action', `/ops/attendance/${x.dataset.extra}/extra`);
      const minutes = form.querySelector('[name="minutes"]');
      minutes.max = x.dataset.max;
      set(form, 'minutes', x.dataset.value);
      $('[data-extra-text]', extraModal).textContent = `${x.dataset.name} · lượt ${x.dataset.range}: có ${x.dataset.max} phút làm thêm. Nhập 0 nếu không tính.`;
      show(extraModal);
      return;
    }
    // Quản lý: các lần nghỉ giữa giờ của một lượt, thêm và xóa (A17-08, SPEC 3.24-08)
    const br = e.target.closest('[data-breaks]');
    const breaksModal = $('#breaks-modal');
    if (br && breaksModal) {
      const form = $('form', breaksModal);
      form.reset();
      ui.clearFieldErrors(form);
      form.setAttribute('action', `/ops/attendance/${br.dataset.breaks}/breaks`);
      $('[data-breaks-text]', breaksModal).textContent = `${br.dataset.name} · lượt ${br.dataset.range}`;
      const list = JSON.parse(br.dataset.list || '[]');
      const ul = $('[data-breaks-list]', breaksModal);
      ul.replaceChildren(...list.map((b) => {
        const li = document.createElement('li');
        const main = document.createElement('span');
        main.className = 'ops-main';
        main.textContent = `${b.text} · ${b.source}`;
        if (b.reason) { const sub = document.createElement('span'); sub.className = 'ops-sub'; sub.textContent = b.reason; main.append(sub); }
        li.append(main);
        if (!b.open) {
          const del = document.createElement('button');
          del.type = 'button';
          del.className = 'btn btn-ghost btn-sm';
          del.dataset.breakDelete = b.id;
          del.dataset.breakText = b.text;
          del.innerHTML = '<i class="bi bi-trash3" aria-hidden="true"></i>Xóa';
          del.setAttribute('aria-label', `Xóa lần nghỉ ${b.text}`);
          li.append(del);
        }
        return li;
      }));
      $('[data-breaks-empty]', breaksModal).hidden = list.length > 0;
      set(form, 'startAt', br.dataset.in);
      set(form, 'endAt', '');
      show(breaksModal);
      return;
    }
    const bd = e.target.closest('[data-break-delete]');
    if (bd && breaksModal) {
      const form = $('form', breaksModal);
      const reason = form.querySelector('[name="reason"]').value.trim();
      if (reason.length < 5) { ui.showFieldErrors(form, { reason: 'Nhập lý do (5–300 ký tự) rồi bấm Xóa.' }); return; }
      (async () => {
        const ok = await ui.confirm({ title: 'Xóa lần nghỉ này?', message: `Lần nghỉ ${bd.dataset.breakText} bị xóa; thao tác được ghi vào nhật ký.`, confirmText: 'Xóa lần nghỉ', cancelText: 'Không xóa', tone: 'danger' });
        if (!ok) return;
        try {
          await ui.api(`/ops/attendance/breaks/${bd.dataset.breakDelete}/delete`, { method: 'POST', body: { reason } });
          location.reload();
        } catch { /* ui.api đã báo */ }
      })();
      return;
    }
    // "Xem nội dung" mở khối details tương ứng (UI P9-12)
    const od = e.target.closest('[data-open-details]');
    if (od) { const det = document.getElementById(od.dataset.openDetails); if (det) det.open = true; }
    // Nút gửi POST sau khi hỏi lại: hủy đề nghị, duyệt đề nghị, xác nhận bảng công, chốt bảng công
    const p = e.target.closest('[data-post]');
    if (p) {
      confirmPost(p.dataset.post, {
        title: p.dataset.confirmTitle, message: p.dataset.confirmText, confirmText: p.dataset.confirmOk,
        cancelText: p.dataset.confirmCancel || 'Không', tone: p.dataset.tone || 'primary',
      });
    }
  });

  // ---------------------------------------------------------------- kiểm tra mở, đóng rạp (A18)
  document.addEventListener('click', async (e) => {
    const b = e.target.closest('[data-checklist-complete]');
    if (!b) return;
    const ok = await ui.confirm({
      title: 'Hoàn tất kiểm tra?', message: 'Ghi tên bạn và giờ hoàn tất. Sau đó vẫn ghi thêm kết quả được nếu cần kiểm lại.',
      confirmText: 'Hoàn tất', cancelText: 'Để sau', tone: 'primary',
    });
    if (ok) $('form[data-checklist-complete-form]').requestSubmit();
  });
  // Bấm Không đạt thì đưa con trỏ vào ô ghi chú cùng dòng
  document.addEventListener('change', (e) => {
    if (e.target.matches('[data-checklist] input[type=radio][value=false]') && e.target.checked) e.target.closest('tr').querySelector('input[name$=".note"]')?.focus();
  });
  // Hồ sơ lao động: ô cam kết thu nhập chỉ bật với hợp đồng dưới 3 tháng, thử việc (A20-04)
  const syncCommitment = () => {
    const type = $('#ec-type');
    const box = $('[data-tax-commitment]');
    if (!type || !box) return;
    const allowed = type.value === 'SHORT_TERM' || type.value === 'PROBATION';
    box.disabled = !allowed;
    if (!allowed) box.checked = false;
  };
  document.addEventListener('change', (e) => { if (e.target.id === 'ec-type') syncCommitment(); });
  syncCommitment();
})();
