/* Form phim (UI A3): hai bảng dòng thêm bớt được – chia doanh thu theo tuần (RentalRules) và KDM theo rạp (Kdms).
   Trước khi gửi, đánh số lại tên ô {Tiền tố}[i].{Tên}; dòng để trống hoàn toàn thì không gửi.
   Poster do ui.js (data-dropzone, tỉ lệ 2:3) tải lên và xóa bằng fetch tới FileController. */
(() => {
  'use strict';
  const form = document.getElementById('movie-form');
  if (!form) return;

  const markDirty = () => form.dispatchEvent(new Event('change', { bubbles: true }));
  const sections = () => Array.from(form.querySelectorAll('[data-rows]'));

  function syncEmpty(section) {
    const empty = section.querySelector('[data-row-empty]');
    if (empty) empty.hidden = section.querySelectorAll('[data-row-list] [data-row]').length > 0;
  }

  function isBlank(row) {
    return Array.from(row.querySelectorAll('[data-name]')).every((x) => x.value === '' || x.value === '0');
  }

  function reindex() {
    sections().forEach((section) => {
      const prefix = section.dataset.rows;
      let i = 0;
      section.querySelectorAll('[data-row-list] [data-row]').forEach((row) => {
        const fields = row.querySelectorAll('[data-name]');
        if (isBlank(row)) { fields.forEach((x) => x.removeAttribute('name')); return; }
        fields.forEach((x) => { x.name = `${prefix}[${i}].${x.dataset.name}`; });
        i++;
      });
    });
  }

  form.addEventListener('click', (e) => {
    const add = e.target.closest('[data-row-add]');
    if (add) {
      const section = add.closest('[data-rows]');
      const tpl = section.querySelector('template[data-row-template]');
      const row = tpl.content.firstElementChild.cloneNode(true);
      const list = section.querySelector('[data-row-list]');
      // Tuần mới gợi ý số kế tiếp
      const week = row.querySelector('[data-name="WeekNumber"]');
      if (week) {
        const max = Math.max(0, ...Array.from(list.querySelectorAll('[data-name="WeekNumber"]')).map((x) => Number(x.value) || 0));
        week.value = String(max + 1);
      }
      list.appendChild(row);
      ui.enhance(row); // ô ngày giờ hiển thị dd/MM/yyyy HH:mm
      syncEmpty(section);
      row.querySelector('input, select')?.focus();
      markDirty();
      return;
    }
    const rm = e.target.closest('[data-row-remove]');
    if (rm) {
      const section = rm.closest('[data-rows]');
      bootstrap.Tooltip.getInstance(rm)?.dispose();
      rm.closest('[data-row]').remove();
      syncEmpty(section);
      markDirty();
    }
  });

  form.addEventListener('submit', reindex);

  // Diễn viên và đoàn làm phim (UI A3-06, SPEC 3.23-15): gợi ý khi gõ (300ms), chọn thì thêm dòng theo vai trò đang chọn; nút lên, xuống đổi thứ tự
  const cast = form.querySelector('[data-cast]');
  if (!cast) return;
  const q = cast.querySelector('[data-cast-q]');
  const box = cast.querySelector('[data-cast-suggest]');
  const roleSel = cast.querySelector('[data-cast-role]');
  const list = cast.querySelector('[data-row-list]');
  const tpl = cast.querySelector('template[data-cast-template]');
  const roleText = { DIRECTOR: 'Đạo diễn', ACTOR: 'Diễn viên' };
  let timer = 0;
  let seq = 0;

  const closeBox = () => { box.hidden = true; box.innerHTML = ''; q.setAttribute('aria-expanded', 'false'); };
  const has = (id, role) => Array.from(list.querySelectorAll('[data-row]'))
    .some((r) => r.querySelector('[data-name="PersonId"]').value === String(id) && r.querySelector('[data-name="Role"]').value === role);

  function addPerson(p) {
    const role = roleSel.value;
    if (has(p.id, role)) { ui.toast.warning(`${p.name} đã có trong danh sách với vai trò ${roleText[role].toLowerCase()}.`); return; }
    const row = tpl.content.firstElementChild.cloneNode(true);
    row.querySelector('[data-name="PersonId"]').value = String(p.id);
    row.querySelector('[data-name="Role"]').value = role;
    row.querySelector('[data-cast-name]').textContent = p.name;
    row.querySelector('[data-cast-sub]').textContent = roleText[role] + (p.year ? ` · ${p.year}` : '');
    if (p.photo) row.querySelector('img').src = p.photo;
    const ch = row.querySelector('[data-name="CharacterName"]');
    ch.setAttribute('aria-label', `Tên nhân vật của ${p.name}`);
    if (role === 'DIRECTOR') { ch.hidden = true; ch.disabled = true; }
    // Đạo diễn đứng trước các diễn viên
    const firstActor = Array.from(list.querySelectorAll('[data-row]')).find((r) => r.querySelector('[data-name="Role"]').value === 'ACTOR');
    if (role === 'DIRECTOR' && firstActor) list.insertBefore(row, firstActor); else list.appendChild(row);
    syncEmpty(cast);
    markDirty();
    q.value = '';
    closeBox();
    if (role === 'ACTOR') ch.focus(); else q.focus();
  }

  async function suggest() {
    const text = q.value.trim();
    if (text.length < 1) { closeBox(); return; }
    const mine = ++seq;
    let items;
    try { items = await ui.api(`${cast.dataset.suggestUrl}?q=${encodeURIComponent(text)}`, { silent: true }); } catch { return; }
    if (mine !== seq) return;
    box.innerHTML = '';
    if (!items || items.length === 0) {
      const li = document.createElement('li');
      li.className = 'cast-suggest-empty';
      li.textContent = 'Không có nghệ sĩ đang hoạt động phù hợp.';
      box.appendChild(li);
    }
    (items || []).forEach((p, i) => {
      const li = document.createElement('li');
      li.setAttribute('role', 'option');
      li.id = `cast-opt-${i}`;
      li.tabIndex = -1;
      const img = document.createElement('img');
      img.src = p.photo || '/img/placeholder-poster.svg';
      img.alt = '';
      img.width = 32; img.height = 32;
      const name = document.createElement('span');
      name.textContent = p.name;
      const year = document.createElement('span');
      year.className = 'small text-muted num';
      year.textContent = p.year ? String(p.year) : '';
      li.append(img, name, year);
      li.addEventListener('mousedown', (e) => { e.preventDefault(); addPerson(p); });
      li.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); addPerson(p); } });
      box.appendChild(li);
    });
    box.hidden = false;
    q.setAttribute('aria-expanded', 'true');
  }

  q.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(suggest, 300); });
  q.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') e.preventDefault(); // Enter ở ô tìm không gửi form
    if (e.key === 'ArrowDown') { e.preventDefault(); box.querySelector('[role="option"]')?.focus(); }
    if (e.key === 'Escape') closeBox();
  });
  box.addEventListener('keydown', (e) => {
    const cur = document.activeElement;
    if (e.key === 'ArrowDown') { e.preventDefault(); cur.nextElementSibling?.focus(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); (cur.previousElementSibling || q).focus(); }
    if (e.key === 'Escape') { closeBox(); q.focus(); }
  });
  q.addEventListener('blur', () => setTimeout(() => { if (!box.contains(document.activeElement)) closeBox(); }, 150));

  cast.addEventListener('click', (e) => {
    const mv = e.target.closest('[data-cast-move]');
    if (!mv) return;
    const row = mv.closest('[data-row]');
    const sib = mv.dataset.castMove === '-1' ? row.previousElementSibling : row.nextElementSibling;
    if (!sib) return;
    if (mv.dataset.castMove === '-1') list.insertBefore(row, sib); else list.insertBefore(sib, row);
    mv.focus();
    markDirty();
  });
})();
