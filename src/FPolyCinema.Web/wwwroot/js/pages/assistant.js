/* assistant.js – C7. Trợ lý đặt vé (UI C7-01 → C7-09, C1-06; SPEC 4.2, 4.4, UC13, UC68).
   - Nút tròn 56px góc phải dưới mở panel 380 × 600 (điện thoại: sheet toàn màn hình); Esc hoặc nút đóng để đóng, trả focus về nút.
   - Gửi câu: POST /assistant/message (kèm lat, lng khi khách đã cho phép dùng vị trí trong tab này – sessionStorage fpc-geo của discovery.js);
     khi chờ hiện skeleton "Đang tìm suất phù hợp…".
   - Câu trả lời dạng khối (SPEC 4.4-01): TEXT là chữ thường không bong bóng (HTML đã mã hóa ở server, chỉ có chữ đậm và xuống dòng); MOVIE_LIST dải thẻ cuộn ngang;
     CINEMA_LIST thẻ rạp (bấm thì hỏi suất tại rạp đó); SHOWTIME_LIST chip suất kèm km; BOOKING_CARD thẻ đặt vé; LOCATION_REQUEST nút xin vị trí và chip tỉnh/thành.
     Trên mỗi câu trả lời có "Xem quá trình thực hiện" (các bước), dưới là "Câu trả lời có hữu ích không?".
   - "Giữ ghế & thanh toán ngay": POST /assistant/hold (giữ ghế qua SeatHoldService như luồng đặt vé thường) rồi chuyển sang bước thanh toán.
     "Đổi lựa chọn": mở trang đặt vé của suất để tự chọn ghế. Thẻ của cuộc trò chuyện cũ chỉ đọc.
   - Ngăn kéo ☰ (khách đã đăng nhập): 20 cuộc gần nhất, mở lại, xóa (hỏi lại bằng ui.confirm), "Cuộc trò chuyện mới".
   - Micro (SpeechRecognition, vi-VN): chữ hiện dần trong ô nhập, khách tự bấm gửi; không gửi âm thanh về máy chủ.
   - Mở lại widget sau khi chuyển trang: GET /assistant/state vẽ lại khung chat của phiên. */
(function () {
  'use strict';
  const root = document.querySelector('[data-assistant]');
  if (!root || !window.ui) return;
  const $ = (s, r = root) => r.querySelector(s);
  const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const money = (n) => ui.money(n);
  const fab = $('[data-assistant-open]');
  const panel = $('#assistant-panel');
  const log = $('[data-assistant-log]');
  const chips = $('[data-assistant-chips]');
  const form = $('[data-assistant-form]');
  const input = $('#assistant-text');
  const down = $('[data-assistant-down]');
  const drawer = $('[data-assistant-drawer]');
  const greeting = log.innerHTML;
  const POSTER = '/img/placeholder-poster.svg';
  let busy = false;
  let loaded = false;
  let conversationId = null;

  // ---------------------------------------------------------------- khung chat
  function scrollEnd() { log.scrollTop = log.scrollHeight; }

  function bubble(text, who) {
    const b = document.createElement('div');
    b.className = 'bubble ' + (who === 'user' ? 'bubble-user' : 'bubble-bot');
    b.textContent = text;
    log.appendChild(b);
    scrollEnd();
    return b;
  }

  function thinking() {
    const b = document.createElement('div');
    b.className = 'agent-thinking';
    b.setAttribute('role', 'status');
    b.innerHTML = '<span>Đang tìm suất phù hợp…</span><span class="skeleton skeleton-line" aria-hidden="true"></span><span class="skeleton skeleton-line short" aria-hidden="true"></span>';
    log.appendChild(b);
    scrollEnd();
    return b;
  }

  /** Chip gợi ý của server (SPEC 4.4-09): {text, showtimeId, cinemaId}. */
  function setChips(list) {
    chips.innerHTML = (list || []).map((c) => {
      const t = typeof c === 'string' ? c : c.text;
      return `<button type="button" class="chip-btn" data-chip${c.showtimeId ? ` data-showtime="${Number(c.showtimeId)}"` : ''}${c.cinemaId ? ` data-cinema="${Number(c.cinemaId)}"` : ''}>${esc(t)}</button>`;
    }).join('');
  }

  // ---------------------------------------------------------------- khối
  function ageBadge(rating, explanation) {
    return `<span class="age-badge age-${esc(rating)}" role="img" aria-label="${esc(explanation)}" title="${esc(explanation)}">${esc(rating)}</span>`;
  }

  function miniMap(card) {
    const rows = (card.map || []).map((r) => {
      const seats = r.seats.map((s) => `<span class="mini-seat${s.state === 'selected' ? ' is-selected' : s.state === 'taken' ? ' is-taken' : ''}" style="--c: ${Number(s.col)}" title="${esc(s.label)}"></span>`).join('');
      return `<div class="mini-row"><span class="mini-row-name">${esc(r.name)}</span><span class="mini-seats" style="--cols: ${Number(card.cols)}">${seats}</span></div>`;
    }).join('');
    return `<div class="mini-map" role="img" aria-label="Sơ đồ quanh cụm ghế ${esc(card.range)}, ghế chọn tô đỏ"><span class="mini-screen" aria-hidden="true"></span><span class="mini-screen-label" aria-hidden="true">Màn hình</span>${rows}</div>`;
  }

  function cardHtml(card, readOnly) {
    const seats = card.seats.map((s) => `<li><strong>${esc(s.label)}</strong> · ${s.score}/100 · ${money(s.price)}</li>`).join('');
    const items = (card.items || []).map((i) => `<div class="line"><span>${i.quantity} × ${esc(i.name)}</span><span class="money">${money(i.price * i.quantity)}</span></div>`).join('');
    const notes = (card.notes || []).length ? `<ul class="agent-notes">${card.notes.map((n) => `<li>${esc(n)}</li>`).join('')}</ul>` : '';
    const actions = readOnly
      ? '<p class="agent-readonly"><i class="bi bi-info-circle" aria-hidden="true"></i>Giá và ghế có thể đã thay đổi</p>'
      : `<div class="agent-actions"><button type="button" class="btn btn-primary" data-agent-hold>Giữ ghế &amp; thanh toán ngay</button>` +
        `<a class="btn btn-ghost" href="${esc(card.bookingUrl)}">Đổi lựa chọn</a></div>`;
    return `<article class="agent-card${readOnly ? ' is-readonly' : ''}" aria-label="Thẻ đặt vé ${esc(card.title)}">` +
      `<div class="agent-card-head"><img src="${esc(card.poster)}" alt="" width="48" height="72" onerror="this.onerror=null;this.src='${POSTER}'" />` +
      `<div class="min-w-0"><h3>${esc(card.title)} ${ageBadge(card.ageRating, card.ageExplanation)}</h3>` +
      `<p>${esc(card.cinema)} · ${esc(card.room)}</p><p><strong>${esc(card.time)}</strong> · ${esc(card.date)} · ${esc(card.format)} · ${esc(card.language)}</p></div></div>` +
      miniMap(card) +
      `<ul class="agent-seats" aria-label="Ghế đề xuất">${seats}</ul>` +
      `<div class="agent-lines"><div class="line"><span>${card.quantity} vé · ${esc(card.range)} · ${card.score}/100</span><span class="money">${money(card.ticketTotal)}</span></div>${items}` +
      `<div class="line total"><span>Tổng tiền</span><span class="money">${money(card.total)}</span></div></div>` + notes + actions + '</article>';
  }

  function moviesHtml(list) {
    return `<div class="agent-movies" role="list" aria-label="Phim">` + list.map((m) => {
      const score = m.score ? `<span class="agent-movie-score"><i class="bi bi-star-fill" aria-hidden="true"></i>${esc(m.score)}${m.reviewCount ? ` (${Number(m.reviewCount)})` : ''}</span>` : '';
      const rank = m.rank ? `<span class="rank-number" aria-hidden="true">${Number(m.rank)}</span><span class="visually-hidden">Hạng ${Number(m.rank)} bán chạy 7 ngày qua</span>` : '';
      return `<a class="agent-movie" role="listitem" href="${esc(m.url)}"><span class="agent-movie-poster">` +
        `<img src="${esc(m.posterUrl || POSTER)}" alt="" width="128" height="192" loading="lazy" onerror="this.onerror=null;this.src='${POSTER}'" />` +
        `<span class="agent-movie-age">${ageBadge(m.ageRating, m.ageExplanation)}</span>${rank}</span>${score}` +
        `<span class="agent-movie-title">${esc(m.title)}</span></a>`;
    }).join('') + '</div>';
  }

  function cinemasHtml(list) {
    return '<ul class="agent-cinemas" aria-label="Rạp">' + list.map((c) =>
      `<li class="agent-cinema"><button type="button" class="agent-cinema-main" data-cinema-pick="${Number(c.id)}" data-name="${esc(c.name)}" aria-label="Xem suất tại ${esc(c.name)}">` +
      `<img src="${esc(c.imageUrl || POSTER)}" alt="" width="56" height="56" loading="lazy" onerror="this.onerror=null;this.src='${POSTER}'" />` +
      `<span class="min-w-0"><strong>${esc(c.name)}</strong><span class="agent-cinema-addr"><i class="bi bi-geo-alt" aria-hidden="true"></i><span>${esc(c.address)}</span></span>` +
      `<span class="agent-cinema-meta">${c.distance ? `<span class="distance-chip">${esc(c.distance)}</span>` : ''}${c.showtimeCount ? `<span>${Number(c.showtimeCount)} suất</span>` : ''}</span></span></button>` +
      `<a class="btn btn-ghost btn-sm" href="${esc(c.mapUrl)}" target="_blank" rel="noopener">Chỉ đường</a></li>`).join('') + '</ul>';
  }

  function showtimesHtml(list) {
    return '<div class="chip-list" aria-label="Các suất tìm được">' + list.map((s) =>
      `<button type="button" class="chip-btn" data-pick="${Number(s.showtimeId)}">${esc(s.label)} · ${esc(s.cinemaName)}${s.distance ? ` · ${esc(s.distance)}` : ''} · còn ${Number(s.freeSeats)} ghế</button>`).join('') + '</div>';
  }

  function locationHtml(loc) {
    return `<div class="agent-location"><p>${esc(loc.reason)}</p>` +
      '<button type="button" class="btn btn-ghost btn-sm" data-geo-allow><i class="bi bi-crosshair" aria-hidden="true"></i>Cho phép dùng vị trí hiện tại</button>' +
      ((loc.cities || []).length ? `<div class="agent-city-chips">${loc.cities.map((c) => `<button type="button" class="chip-btn" data-city="${esc(c)}">Tìm rạp ở ${esc(c)}</button>`).join('')}</div>` : '') +
      '</div>';
  }

  function blockHtml(b) {
    switch (b.type) {
      case 'TEXT': return `<div class="agent-text">${b.html || ''}</div>`; // HTML do server mã hóa, chỉ có <strong> và <br>
      case 'MOVIE_LIST': return moviesHtml(b.movies || []);
      case 'CINEMA_LIST': return cinemasHtml(b.cinemas || []);
      case 'SHOWTIME_LIST': return showtimesHtml(b.showtimes || []);
      case 'BOOKING_CARD': return b.card ? cardHtml(b.card, b.readOnly) : '';
      case 'LOCATION_REQUEST': return b.location ? locationHtml(b.location) : '';
      default: return '';
    }
  }

  function feedbackHtml(index, choice) {
    const btn = (val, label) => `<button type="button" class="pill-btn${choice === val ? ' is-active' : ''}" data-feedback="${val ? 1 : 0}" aria-pressed="${choice === val}">${label}</button>`;
    return `<div class="agent-feedback" data-feedback-for="${Number(index)}"><span>Câu trả lời có hữu ích không?</span>${btn(true, '👍 Có')}${btn(false, '👎 Không')}</div>`;
  }

  /** Vẽ một câu trả lời; trả phần tử đầu để cuộn tới. */
  function renderAnswer(a, opts = {}) {
    const wrap = document.createElement('div');
    wrap.className = 'agent-answer';
    const steps = (a.steps || []).length
      ? `<details class="agent-steps"><summary>Xem quá trình thực hiện</summary><ul>${a.steps.map((s) => `<li><i class="bi bi-check2" aria-hidden="true"></i>${esc(s.text)}</li>`).join('')}</ul></details>`
      : '';
    wrap.innerHTML = steps + (a.blocks || []).map(blockHtml).join('') + (opts.feedback !== false && a.index ? feedbackHtml(a.index, opts.choice) : '');
    log.appendChild(wrap);
    scrollEnd();
    return wrap;
  }

  function render(answer) {
    const first = renderAnswer(answer);
    setChips(answer.chips);
    // Câu trả lời dài (có thẻ): cuộn tới đầu câu trả lời để thấy cả thẻ từ trên xuống
    if ((answer.blocks || []).some((b) => b.type !== 'TEXT')) log.scrollTop = Math.max(0, first.offsetTop - log.offsetTop - 8);
  }

  // ---------------------------------------------------------------- gửi
  async function send(text, extra = {}) {
    if (busy) return;
    text = (text || '').trim();
    if (!text && !extra.showtimeId && !extra.cinemaId) { input.focus(); return; }
    busy = true;
    if (extra.echo || text) bubble(extra.echo || text, 'user');
    const wait = thinking();
    try {
      const body = { text };
      if (extra.showtimeId) body.showtimeId = extra.showtimeId;
      if (extra.cinemaId) body.cinemaId = extra.cinemaId;
      if (extra.city) body.city = extra.city;
      // Vị trí khách đã cho phép trong tab này (SPEC 3.23-05): chỉ gửi kèm form, máy chủ giữ trong phiên, không lưu
      const pos = extra.pos || (window.fpcGeo && window.fpcGeo.get());
      if (pos) { body.lat = pos.lat; body.lng = pos.lng; }
      const answer = await ui.api('/assistant/message', { method: 'POST', body, silent: true });
      wait.remove();
      render(answer);
    } catch (e) {
      wait.remove();
      bubble(e.message || 'Trợ lý đang bận. Bạn thử lại sau ít phút nhé.', 'bot');
    } finally {
      busy = false;
    }
  }

  function clearLog(html) {
    log.innerHTML = html ?? greeting;
  }

  async function restore() {
    if (loaded) return;
    loaded = true;
    try {
      const s = await ui.api('/assistant/state', { silent: true });
      conversationId = s.conversationId || null;
      const fb = s.feedback || {};
      if (s.transcript && s.transcript.length) {
        s.transcript.forEach((t) => {
          if (t.role === 'user') bubble(t.text, 'user');
          else if (t.role === 'divider') log.insertAdjacentHTML('beforeend', `<div class="assistant-divider"><span>${esc(t.text)}</span></div>`);
          else if (t.answer) renderAnswer(t.answer, { choice: fb[String(t.answer.index)] });
        });
      }
      setChips(s.chips);
    } catch { /* chưa có hội thoại thì giữ lời chào */ }
  }

  function open() {
    panel.hidden = false;
    fab.setAttribute('aria-expanded', 'true');
    restore();
    setTimeout(() => input.focus(), 50);
  }

  function close() {
    panel.hidden = true;
    fab.setAttribute('aria-expanded', 'false');
    fab.focus();
  }

  fab.addEventListener('click', () => (panel.hidden ? open() : close()));
  $('[data-assistant-close]').addEventListener('click', close);
  panel.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape') return;
    if (drawer && !drawer.hidden) { toggleDrawer(false); return; }
    close();
  });

  async function startNew() {
    try {
      const r = await ui.api('/assistant/reset', { method: 'POST' });
      conversationId = null;
      clearLog();
      setChips(r.chips);
    } catch { /* ui.api đã báo lỗi */ }
  }
  $('[data-assistant-reset]').addEventListener('click', startNew);

  // Nút ⌄: hiện khi khách cuộn lên xa cuối hơn 200px (UI C7-08)
  log.addEventListener('scroll', () => { down.hidden = log.scrollHeight - log.scrollTop - log.clientHeight <= 200; });
  down.addEventListener('click', () => { log.scrollTo({ top: log.scrollHeight, behavior: 'smooth' }); });

  // ---------------------------------------------------------------- lịch sử (UI C7-08, SPEC 4.4-11)
  const convs = $('[data-assistant-convs]');
  const historyBtn = $('[data-assistant-history]');

  function toggleDrawer(show) {
    if (!drawer) return;
    drawer.hidden = !show;
    historyBtn?.setAttribute('aria-expanded', show ? 'true' : 'false');
    if (show) loadConversations(); else historyBtn?.focus();
  }

  async function loadConversations() {
    convs.innerHTML = '<li class="text-muted small">Đang tải…</li>';
    try {
      const r = await ui.api('/assistant/conversations', { silent: true });
      convs.innerHTML = r.items.length
        ? r.items.map((c) => `<li class="${c.id === conversationId ? 'is-current' : ''}"><button type="button" class="assistant-conv" data-conv-open="${Number(c.id)}">` +
          `<span class="assistant-conv-title">${esc(c.title)}</span><span class="assistant-conv-when">${esc(c.when)}</span></button>` +
          `<button type="button" class="btn btn-ghost btn-icon btn-sm" data-conv-delete="${Number(c.id)}" data-title="${esc(c.title)}" aria-label="Xóa cuộc trò chuyện ${esc(c.title)}"><i class="bi bi-trash" aria-hidden="true"></i></button></li>`).join('')
        : '<li class="text-muted small">Chưa có cuộc trò chuyện nào.</li>';
    } catch (e) {
      convs.innerHTML = `<li class="text-muted small">${esc(e.message || 'Không tải được danh sách.')}</li>`;
    }
  }

  async function openConversation(id) {
    try {
      const h = await ui.api('/assistant/conversations/' + id, { silent: true });
      conversationId = h.id;
      clearLog(`<div class="assistant-divider"><span>Cuộc trò chuyện ${esc(h.started)}</span></div>`);
      h.messages.forEach((m) => {
        if (m.sender === 'USER') bubble(m.text, 'user');
        else renderAnswer({ blocks: m.blocks, steps: [] }, { feedback: false });
      });
      setChips(null);
      ui.api('/assistant/state', { silent: true }).then((s) => setChips(s.chips)).catch(() => {});
      toggleDrawer(false);
      scrollEnd();
    } catch (e) { ui.toast.error(e.message || 'Không mở được cuộc trò chuyện.'); }
  }

  async function deleteConversation(btn) {
    const id = Number(btn.dataset.convDelete);
    const ok = await ui.confirm({
      title: 'Xóa cuộc trò chuyện', message: `Xóa "${btn.dataset.title}"? Bạn không xem lại được cuộc trò chuyện này nữa.`,
      confirmText: 'Xóa', cancelText: 'Giữ lại', tone: 'danger',
    });
    if (!ok) return;
    try {
      const r = await ui.api(`/assistant/conversations/${id}/delete`, { method: 'POST' });
      if (id === conversationId) { conversationId = null; clearLog(); setChips(r.chips); }
      loadConversations();
    } catch { /* ui.api đã báo lỗi */ }
  }

  historyBtn?.addEventListener('click', () => toggleDrawer(drawer.hidden));
  $('[data-assistant-drawer-close]')?.addEventListener('click', () => toggleDrawer(false));
  $('[data-assistant-new]')?.addEventListener('click', async () => { await startNew(); toggleDrawer(false); input.focus(); });

  // ---------------------------------------------------------------- micro (SPEC 4.4-13, UI C7-09)
  const mic = $('[data-assistant-mic]');
  const hint = $('[data-assistant-mic-hint]');
  const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
  let rec = null;
  if (SR && mic) {
    mic.hidden = false;
    const setListening = (on) => { mic.classList.toggle('is-listening', on); mic.setAttribute('aria-pressed', on ? 'true' : 'false'); };
    mic.addEventListener('click', () => {
      if (rec) { rec.stop(); return; }
      try { if (!localStorage.getItem('fpc-mic-hint')) { hint.hidden = false; localStorage.setItem('fpc-mic-hint', '1'); } } catch { hint.hidden = false; }
      const base = input.value.trim();
      let failed = false;
      rec = new SR();
      rec.lang = 'vi-VN';
      rec.interimResults = true;
      rec.continuous = false;
      rec.onresult = (e) => {
        let said = '';
        for (let i = 0; i < e.results.length; i++) said += e.results[i][0].transcript;
        input.value = (base ? base + ' ' : '') + said.trim();
      };
      rec.onerror = (e) => {
        if (e.error === 'aborted' || failed) return;
        failed = true;
        ui.toast.warning('Không dùng được micro. Bạn hãy gõ câu hỏi nhé.');
      };
      rec.onend = () => { rec = null; setListening(false); input.focus(); };
      try { rec.start(); setListening(true); } catch { rec = null; setListening(false); ui.toast.warning('Không dùng được micro. Bạn hãy gõ câu hỏi nhé.'); }
    });
  }

  // Liên kết mở thẳng trợ lý: #tro-ly, hoặc #tro-ly?q=câu hỏi (ví dụ từ banner gợi ý)
  if (location.hash.startsWith('#tro-ly')) {
    const q = new URLSearchParams(location.hash.split('?')[1] || '').get('q');
    open();
    if (q) send(q);
  }

  form.addEventListener('submit', (e) => {
    e.preventDefault();
    if (rec) rec.stop();
    const text = input.value;
    input.value = '';
    send(text);
  });

  // ---------------------------------------------------------------- bấm trong khung
  root.addEventListener('click', async (e) => {
    const conv = e.target.closest('[data-conv-open]');
    if (conv) { openConversation(Number(conv.dataset.convOpen)); return; }
    const del = e.target.closest('[data-conv-delete]');
    if (del) { deleteConversation(del); return; }
    const chip = e.target.closest('[data-chip]');
    if (chip) { send(chip.textContent, { showtimeId: Number(chip.dataset.showtime) || null, cinemaId: Number(chip.dataset.cinema) || null }); return; }
    const pick = e.target.closest('[data-pick]');
    if (pick) { send('', { showtimeId: Number(pick.dataset.pick), echo: pick.textContent }); return; }
    const cinema = e.target.closest('[data-cinema-pick]');
    if (cinema) { send(`Xem suất tại ${cinema.dataset.name}`, { cinemaId: Number(cinema.dataset.cinemaPick) }); return; }
    const city = e.target.closest('[data-city]');
    if (city) { send(city.textContent, { city: city.dataset.city }); return; }
    const allow = e.target.closest('[data-geo-allow]');
    if (allow) {
      // Hộp giải thích trước, rồi mới hỏi trình duyệt (SPEC 3.23-04..06, dùng chung discovery.js)
      const pos = window.fpcGeo ? await window.fpcGeo.ask(allow) : null;
      if (pos) send('Rạp gần tôi', { pos });
      return;
    }
    const fb = e.target.closest('[data-feedback]');
    if (fb) {
      const row = fb.closest('[data-feedback-for]');
      try {
        const r = await ui.api('/assistant/feedback', { method: 'POST', body: { index: Number(row.dataset.feedbackFor), helpful: fb.dataset.feedback === '1' }, silent: true });
        row.querySelectorAll('[data-feedback]').forEach((b) => {
          const on = r.helpful !== null && (b.dataset.feedback === '1') === r.helpful;
          b.classList.toggle('is-active', on);
          b.setAttribute('aria-pressed', on ? 'true' : 'false');
        });
      } catch (err) { ui.toast.error(err.message || 'Chưa ghi được đánh giá.'); }
      return;
    }
    const hold = e.target.closest('[data-agent-hold]');
    if (hold) {
      if (root.dataset.customer !== '1') {
        // Giữ ghế cần tài khoản khách hàng; thẻ đặt vé vẫn nằm trong phiên trợ lý sau khi đăng nhập
        bubble(root.dataset.signedIn === '1'
          ? 'Giữ ghế và thanh toán online dành cho tài khoản khách hàng. Bạn đăng nhập bằng tài khoản khách để tiếp tục nhé.'
          : 'Bạn đăng nhập tài khoản khách để giữ ghế. Thẻ đặt vé vẫn được giữ trong trợ lý; đăng nhập xong bạn mở lại trợ lý và bấm giữ ghế.', 'bot');
        if (root.dataset.signedIn !== '1') setTimeout(() => { location.href = '/Login/Login?ReturnUrl=' + encodeURIComponent(location.pathname + location.search); }, 1500);
        return;
      }
      try {
        const r = await ui.api('/assistant/hold', { method: 'POST', button: hold });
        location.href = r.redirect;
      } catch { /* ui.api đã báo lỗi (ghế vừa có người giữ, chưa đăng nhập…) */ }
    }
  });
})();
