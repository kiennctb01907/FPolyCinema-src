/* Khám phá cho khách (Phase 9, SPEC 3.23-04..11, UI C9-04, C9-05, C2-17).
   - Nút "Gần bạn" [data-geo-near]: hộp giải thích trước (ui.confirm), chỉ khi khách bấm "Tiếp tục" mới gọi getCurrentPosition.
   - Vị trí giữ trong sessionStorage khóa fpc-geo (mất khi đóng tab), gửi kèm lat, lng tới /cinemas/nearby để server tính khoảng cách.
   - Danh sách rạp [data-geo-list], nhóm lịch chiếu [data-cinema-id], chip tên rạp [data-geo-chips] sắp lại và thêm số km.
   - Bộ chọn rạp ở header có thêm mục "Rạp gần bạn nhất" khi đã có vị trí.
   - Hộp thoại bản đồ (#map-modal) và dải chip ngày cuộn ngang có nút ‹ ›. */
(() => {
  'use strict';
  const KEY = 'fpc-geo';
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
  const meta = document.querySelector('meta[name="geo-timeout"]');
  const timeoutMs = (parseInt(meta?.content, 10) || 10) * 1000;

  const geo = {
    get() {
      try {
        const v = JSON.parse(sessionStorage.getItem(KEY) || 'null');
        return v && Number.isFinite(v.lat) && Number.isFinite(v.lng) ? v : null;
      } catch { return null; }
    },
    set(lat, lng) { try { sessionStorage.setItem(KEY, JSON.stringify({ lat, lng })); } catch { /* chế độ riêng tư */ } },
  };
  window.fpcGeo = geo;

  // SPEC 3.23-06: từ chối, hết giờ, không hỗ trợ hoặc không phải HTTPS/localhost
  function fail() {
    ui.toast.warning('Chưa lấy được vị trí của bạn. Bạn có thể chọn tỉnh/thành để xem rạp gần đó.');
    const city = $('[data-geo-city]');
    if (city) { city.hidden = false; city.focus(); if (typeof city.showPicker === 'function') { try { city.showPicker(); } catch { /* trình duyệt không cho mở */ } } }
  }

  /** Hỏi vị trí (SPEC 3.23-04): hộp giải thích, rồi getCurrentPosition. Trả về {lat,lng} hoặc null. */
  async function ask(button) {
    const ok = await ui.confirm({
      title: 'Cho phép dùng vị trí',
      message: 'FPoly Cinema dùng vị trí của bạn một lần để sắp các rạp theo khoảng cách. Vị trí không được lưu lại.',
      confirmText: 'Tiếp tục', cancelText: 'Để sau', icon: 'bi-geo-alt-fill', iconTone: 'tone-info', large: true,
    });
    if (!ok) return null;
    if (!window.isSecureContext || !('geolocation' in navigator)) { fail(); return null; }
    ui.busy(button, true);
    try {
      const pos = await new Promise((resolve, reject) =>
        navigator.geolocation.getCurrentPosition(resolve, reject, { enableHighAccuracy: false, timeout: timeoutMs, maximumAge: 600000 }));
      const v = { lat: Math.round(pos.coords.latitude * 1e6) / 1e6, lng: Math.round(pos.coords.longitude * 1e6) / 1e6 };
      geo.set(v.lat, v.lng);
      return v;
    } catch {
      fail();
      return null;
    } finally {
      ui.busy(button, false);
    }
  }
  geo.ask = ask;

  /** Thứ tự rạp theo vị trí từ server: [{id, name, km, distance, nearest}] hoặc null khi lỗi. */
  async function nearby(pos, extra = {}) {
    const q = new URLSearchParams({ lat: pos.lat, lng: pos.lng });
    Object.entries(extra).forEach(([k, v]) => { if (v) q.set(k, v); });
    try {
      const data = await ui.api('/cinemas/nearby?' + q.toString(), { silent: true });
      return data && data.located ? data.items : null;
    } catch { return null; }
  }
  geo.nearby = nearby;

  function setDistance(host, item) {
    const chip = host.querySelector('[data-distance]');
    if (!chip) return;
    if (item && item.distance) { chip.textContent = item.distance; chip.hidden = false; chip.setAttribute('aria-label', 'Cách bạn ' + item.distance); }
    else { chip.textContent = ''; chip.hidden = true; }
  }

  /** Sắp các phần tử con có data-cinema-id của container theo thứ tự server trả; phần tử không có trong danh sách giữ ở cuối. */
  function reorder(container, items) {
    const rank = new Map(items.map((it, i) => [String(it.id), i]));
    const byId = new Map(items.map((it) => [String(it.id), it]));
    const kids = $$(':scope > [data-cinema-id]', container);
    kids.sort((a, b) => (rank.get(a.dataset.cinemaId) ?? 1e6) - (rank.get(b.dataset.cinemaId) ?? 1e6))
      .forEach((el) => { container.appendChild(el); setDistance(el, byId.get(el.dataset.cinemaId)); });
    return byId;
  }

  async function apply(pos) {
    if (!pos) return;
    const list = $('[data-geo-list]');
    const form = $('[data-cinema-filter]');
    const items = await nearby(pos, form ? { city: form.city?.value, q: form.q?.value } : {});
    if (!items) return;
    // Trang danh sách rạp (SPEC 3.23-08): sắp theo km, badge "Gần bạn nhất" cho rạp đầu
    if (list) {
      const byId = reorder(list, items);
      $$('[data-cinema-id]', list).forEach((card) => {
        const badge = card.querySelector('[data-nearest]');
        if (badge) badge.hidden = !byId.get(card.dataset.cinemaId)?.nearest;
      });
    }
    // Lịch chiếu ở trang chi tiết phim (nhóm theo rạp) và chip rạp ở trang lịch chiếu chung (SPEC 3.23-11)
    $$('.cust-schedule-group[data-cinema-id]').forEach((g) => g.parentElement.dataset.geoSort = '1');
    $$('[data-geo-sort]').forEach((host) => {
      const groups = $$(':scope > .cust-schedule-group[data-cinema-id]', host);
      if (!groups.length) return;
      const rank = new Map(items.map((it, i) => [String(it.id), i]));
      const byId = new Map(items.map((it) => [String(it.id), it]));
      const anchor = groups[0].previousSibling;
      groups.sort((a, b) => (rank.get(a.dataset.cinemaId) ?? 1e6) - (rank.get(b.dataset.cinemaId) ?? 1e6));
      let ref = anchor;
      groups.forEach((g) => { if (ref) ref.after(g); else host.prepend(g); ref = g; setDistance(g, byId.get(g.dataset.cinemaId)); });
    });
    $$('[data-geo-chips]').forEach((box) => reorder(box, items));
    $$('[data-geo-note]').forEach((n) => { n.hidden = false; });
    $$('[data-geo-near]').forEach((b) => { b.setAttribute('aria-pressed', 'true'); b.classList.add('is-active'); });
    pickerOption(items);
  }
  geo.apply = () => apply(geo.get());

  // Bộ chọn rạp ở header (SPEC 3.23-11): mục "Rạp gần bạn nhất" chọn rạp có khoảng cách nhỏ nhất
  function pickerOption(items) {
    const best = items.find((it) => it.nearest);
    if (!best) return;
    $$('select[data-cinema-picker]').forEach((sel) => {
      let opt = sel.querySelector('option[data-geo-nearest]');
      if (!opt) { opt = document.createElement('option'); opt.dataset.geoNearest = '1'; sel.prepend(opt); }
      opt.value = String(best.id);
      opt.textContent = 'Rạp gần bạn nhất · ' + best.name + ' (' + best.distance + ')';
    });
  }

  document.addEventListener('click', async (e) => {
    const near = e.target.closest('[data-geo-near]');
    if (near) {
      e.preventDefault();
      // Bấm lại "Gần bạn" thì luôn hỏi lại (không tự hỏi khi tải trang, SPEC 3.23-06)
      const pos = await ask(near);
      if (pos) await apply(pos);
      return;
    }
    const mapBtn = e.target.closest('[data-map-embed]');
    if (mapBtn) { openMap(mapBtn); return; }
    const scr = e.target.closest('[data-scroll]');
    if (scr) {
      const track = scr.closest('[data-scroller]')?.querySelector('[data-scroller-track]');
      if (track) track.scrollBy({ left: Number(scr.dataset.scroll) * track.clientWidth * 0.8, behavior: 'smooth' });
    }
  });

  // Bộ chọn tỉnh/thành mở ra ở lịch chiếu khi không lấy được vị trí: chọn xong sang danh sách rạp của tỉnh/thành đó (SPEC 3.23-06)
  document.addEventListener('change', (e) => {
    const sel = e.target.closest('[data-geo-city-go]');
    if (sel && sel.value) window.location.href = '/cinemas?city=' + encodeURIComponent(sel.value);
  });

  // Hộp thoại bản đồ (SPEC 3.23-10): gắn src khi mở, gỡ khi đóng để không tải ngầm
  function openMap(btn) {
    const host = $('#map-modal');
    if (!host || !window.bootstrap) return;
    const frame = host.querySelector('[data-map-frame]');
    host.querySelector('#map-modal-title').textContent = btn.dataset.mapTitle;
    host.querySelector('[data-map-name]').textContent = btn.dataset.mapTitle;
    host.querySelector('[data-map-address-text]').textContent = btn.dataset.mapAddress || '';
    const dir = host.querySelector('[data-map-dir-link]');
    dir.href = btn.dataset.mapDir;
    dir.setAttribute('aria-label', 'Chỉ đường tới ' + btn.dataset.mapTitle + ' (mở tab mới)');
    frame.title = btn.dataset.mapTitle;
    frame.src = btn.dataset.mapEmbed;
    const modal = bootstrap.Modal.getOrCreateInstance(host);
    host.addEventListener('hidden.bs.modal', () => { frame.removeAttribute('src'); btn.focus(); }, { once: true });
    modal.show();
  }

  // Dải cuộn ngang có nút ‹ › (UI C2-17): chỉ hiện nút khi còn phần bị che
  function initScroller(box) {
    const track = box.querySelector('[data-scroller-track]');
    const prev = box.querySelector('[data-scroll="-1"]'), next = box.querySelector('[data-scroll="1"]');
    if (!track || !prev || !next) return;
    const sync = () => {
      prev.hidden = track.scrollLeft <= 2;
      next.hidden = track.scrollLeft + track.clientWidth >= track.scrollWidth - 2;
    };
    track.addEventListener('scroll', sync, { passive: true });
    window.addEventListener('resize', sync);
    const active = track.querySelector('.is-active');
    if (active && active.offsetLeft + active.offsetWidth > track.clientWidth) track.scrollLeft = active.offsetLeft - 16;
    sync();
  }

  function init() {
    $$('[data-scroller]').forEach((b) => { if (!b.dataset.init) { b.dataset.init = '1'; initScroller(b); } });
    // Đã có vị trí trong phiên (tab này) thì áp dụng ngay; chưa có thì không tự hỏi
    const pos = geo.get();
    if (pos) apply(pos);
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
  // Vùng lịch chiếu tải lại bằng ui.loadRegion thì sắp lại
  document.addEventListener('region:loaded', () => { $$('[data-scroller]').forEach((b) => { if (!b.dataset.init) { b.dataset.init = '1'; initScroller(b); } }); if (geo.get()) apply(geo.get()); });
})();
