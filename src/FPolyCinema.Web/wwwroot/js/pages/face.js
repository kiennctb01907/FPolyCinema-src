/* face.js – máy chấm công khuôn mặt (UI P12), chấm khuôn mặt trên điện thoại (UI P9-11) và đăng ký khuôn mặt (UI P13), SPEC 3.20, 3.25.
   Thư viện Human (wwwroot/lib/human, MIT) chạy trong trình duyệt: phát hiện mặt, lưới điểm mặt (để biết chớp mắt, quay đầu),
   điểm chống giả mạo (real), điểm sự sống (live) và vector đặc trưng 1024 số (embedding). Máy chủ so khớp và quyết định.
   Thử thách sự sống: nhìn thẳng → nhắm mắt rồi mở ra (6 giây chưa được thì há miệng) → quay đầu sang hướng ngẫu nhiên → lấy mẫu.
   Nhắm mắt đo theo mức mở mắt bình thường của chính người đó, không dùng ngưỡng cố định của Human. Mẫu là trung bình 5 khung rõ.
   Ảnh gửi kèm là ảnh nhỏ JPEG, không quá data-photo-max-kb KB. */
import { Human } from '/lib/human/dist/human.esm.js';

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
const root = $('[data-kiosk]');
if (root) init(root);

function init(root) {
  const mode = root.dataset.kiosk;
  const maxKb = Number(root.dataset.photoMaxKb || 60);
  const camera = $('[data-kiosk-camera]', root);
  const result = $('[data-kiosk-result]', root);
  const video = $('[data-face-video]', root);
  const oval = $('.face-oval', root);
  const stepText = $('[data-face-step]', root);
  const progress = $('[data-face-progress]', root);
  const human = new Human({
    modelBasePath: '/lib/human/models/',
    backend: 'webgl',
    debug: false,
    cacheSensitivity: 0,
    filter: { enabled: true, flip: false, equalization: false },
    gesture: { enabled: false },
    body: { enabled: false }, hand: { enabled: false }, object: { enabled: false }, segmentation: { enabled: false },
    face: {
      enabled: true,
      detector: { modelPath: 'blazeface.json', rotation: false, maxDetected: 2, minConfidence: 0.5, return: false },
      mesh: { enabled: true, modelPath: 'facemesh.json' },
      attention: { enabled: false }, iris: { enabled: false }, emotion: { enabled: false }, gear: { enabled: false },
      description: { enabled: true, modelPath: 'faceres.json' },
      antispoof: { enabled: true, modelPath: 'antispoof.json' },
      liveness: { enabled: true, modelPath: 'liveness.json' },
    },
  });
  let loading = null;
  let stream = null;
  let cancelled = false;
  let backTimer = null;
  let person = null;

  const loadModels = () => (loading ??= human.load());
  // Tải mô hình sẵn khi mở trang để lần chấm đầu không phải chờ lâu
  loadModels().catch(() => { /* báo khi người dùng bắt đầu */ });

  // ---------------------------------------------------------------- màn hình
  const sections = $$('.kiosk-body, [data-kiosk-result]', root);
  function showOnly(el) { sections.forEach((s) => { s.hidden = s !== el; }); }
  function setWho(name) { $$('[data-face-who]', root).forEach((e) => { e.textContent = name; }); }
  function step(text, pct) { stepText.textContent = text; if (pct !== undefined) progress.value = pct; }

  function showResult(tone, icon, title, sub, reasons, buttons = {}) {
    clearTimeout(backTimer);
    result.classList.remove('is-ok', 'is-warn', 'is-reject');
    result.classList.add(tone);
    $('[data-result-icon]', result).className = 'bi kiosk-result-icon ' + icon;
    $('[data-result-title]', result).textContent = title;
    $('[data-result-sub]', result).textContent = sub || '';
    $('[data-result-reasons]', result).replaceChildren(...(reasons || []).map((r) => { const li = document.createElement('li'); li.textContent = r; return li; }));
    const retry = $('[data-result-retry]', result);
    const submit = $('[data-result-submit]', result);
    if (retry) retry.hidden = !buttons.retry;
    if (submit) submit.hidden = !buttons.submit;
    showOnly(result);
    // Máy chấm công: sau 6 giây tự về danh sách tên (UI P12-03); còn nút cần bấm thì chờ lâu hơn
    if (mode === 'punch') backTimer = setTimeout(backToList, buttons.retry || buttons.submit ? 20000 : 6000);
  }

  function backToList() {
    clearTimeout(backTimer);
    stopCamera();
    // Máy chấm công đang mất mạng thì không tải lại trang (không tải được), chỉ về danh sách tên
    if (mode === 'mobile' || (mode === 'punch' && navigator.onLine && !root.querySelector('[data-offline-banner]:not([hidden])'))) { location.reload(); return; }
    if (mode === 'punch') { showOnly($('[data-kiosk-list]', root)); return; }
    showOnly($('[data-enroll-pick]', root));
  }

  // ---------------------------------------------------------------- camera
  async function startCamera() {
    if (!window.isSecureContext || !navigator.mediaDevices?.getUserMedia) {
      throw new Error('Trình duyệt chỉ cho dùng camera trên trang HTTPS hoặc localhost. Nhờ quản lý mở máy chấm công bằng địa chỉ HTTPS.');
    }
    try {
      stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'user', width: { ideal: 640 }, height: { ideal: 480 } }, audio: false });
    } catch (e) {
      if (e && (e.name === 'NotAllowedError' || e.name === 'SecurityError')) {
        throw new Error('Camera đang bị chặn. Bấm biểu tượng camera hoặc ổ khóa trên thanh địa chỉ, chọn Cho phép, rồi tải lại trang.');
      }
      if (e && (e.name === 'NotFoundError' || e.name === 'OverconstrainedError')) throw new Error('Máy này không có camera. Cắm camera rồi tải lại trang.');
      if (e && e.name === 'NotReadableError') throw new Error('Camera đang được ứng dụng khác dùng. Đóng ứng dụng đó rồi thử lại.');
      throw new Error('Không mở được camera. Bạn tải lại trang và thử lại.');
    }
    video.srcObject = stream;
    await video.play();
  }

  function stopCamera() {
    if (stream) stream.getTracks().forEach((t) => t.stop());
    stream = null;
    video.srcObject = null;
    oval?.classList.remove('is-good');
  }

  // ---------------------------------------------------------------- đo trên lưới điểm mặt (468 điểm kiểu MediaPipe)
  // Các bước thử thách chỉ chạy phát hiện mặt và lưới điểm (LIGHT) để đủ nhanh bắt được cái nhắm mắt;
  // ba mô hình nặng (vector đặc trưng, chống giả mạo, sự sống) chỉ chạy lúc lấy mẫu (FULL). Human giữ cấu hình của lần gọi trước
  // nên mỗi lần gọi đều ghi rõ cả ba khóa.
  const LIGHT = { face: { description: { enabled: false }, antispoof: { enabled: false }, liveness: { enabled: false } } };
  const FULL = { face: { description: { enabled: true }, antispoof: { enabled: true }, liveness: { enabled: true } } };
  const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
  const hasMesh = (face) => Array.isArray(face.mesh) && face.mesh.length >= 400;

  /** Độ lệch mũi so với giữa hai khóe mắt ngoài, chia khoảng cách hai mắt; dương là người quay sang trái của họ (ảnh camera chưa lật). */
  function turn(face) {
    if (!hasMesh(face)) return 0;
    const m = face.mesh;
    const mid = (m[33][0] + m[263][0]) / 2;
    const w = Math.abs(m[263][0] - m[33][0]) || 1;
    return (m[1][0] - mid) / w;
  }

  /** Độ mở mắt trung bình hai mắt: chiều cao mí (hai cặp điểm) chia chiều rộng mắt. Không phụ thuộc người đứng gần hay xa. */
  function eyeOpen(face) {
    if (!hasMesh(face)) return null;
    const m = face.mesh;
    const one = (a, b, u1, l1, u2, l2) => (dist(m[u1], m[l1]) + dist(m[u2], m[l2])) / (2 * (dist(m[a], m[b]) || 1));
    return (one(33, 133, 160, 144, 158, 153) + one(263, 362, 385, 380, 387, 373)) / 2;
  }

  /** Độ há miệng: khoảng cách hai môi trong chia chiều rộng miệng. */
  function mouthOpen(face) {
    if (!hasMesh(face)) return null;
    const m = face.mesh;
    return dist(m[13], m[14]) / (dist(m[78], m[308]) || 1);
  }

  /** Ngẩng hoặc cúi (radian) nếu Human trả về; không có thì coi như nhìn thẳng. */
  const pitch = (face) => Math.abs(face.rotation?.angle?.pitch ?? 0);

  function percentile(values, p) {
    const s = [...values].sort((a, b) => a - b);
    return s[Math.min(s.length - 1, Math.floor(p * s.length))];
  }

  /**
   * Theo dõi nhắm mắt theo chính người đứng trước máy, không dùng ngưỡng cố định: mức mở bình thường là phân vị 80 của các khung
   * gần đây; tụt dưới 65% mức đó (đang nhắm) rồi mở lại trên 85% là một lần nhắm mắt.
   */
  function eyeTracker() {
    const seen = [];
    let closed = false;
    const base = () => (seen.length >= 3 ? percentile(seen, 0.8) : null);
    return {
      base,
      /** Ghi một khung; trả về true khi vừa nhắm rồi mở xong. */
      add(v) {
        if (v == null) return false;
        const b = base();
        seen.push(v);
        if (seen.length > 120) seen.shift();
        if (b == null) return false;
        if (!closed && v < 0.65 * b) closed = true;
        else if (closed && v > 0.85 * b) { closed = false; return true; }
        return false;
      },
      /** Mắt đang mở tự nhiên (dùng khi lấy mẫu). */
      isOpen(v) { const b = base(); return v == null || b == null || v >= 0.75 * b; },
    };
  }

  /** Theo dõi há miệng: mức ngậm bình thường là phân vị 30; há rõ hơn mức đó 0,2 (và trên 0,3) trong 2 khung liên tiếp là đạt. */
  function mouthTracker() {
    const seen = [];
    let open = 0;
    return {
      add(v) {
        if (v == null) return false;
        const b = seen.length >= 3 ? percentile(seen, 0.3) : 0.05;
        seen.push(v);
        if (seen.length > 120) seen.shift();
        open = v > Math.max(0.3, b + 0.2) ? open + 1 : 0;
        return open >= 2;
      },
    };
  }

  /** Độ giống 0–1 như hàm similarity của Human (cùng công thức với FaceRules.Similarity ở máy chủ), dùng để bỏ khung bị nhòe. */
  function similarity(a, b) {
    let s = 0;
    for (let i = 0; i < a.length; i++) { const d = a[i] - b[i]; s += d * d; }
    const d = Math.round(100 * 25 * s) / 100;
    if (d === 0) return 1;
    return Math.max(0, Math.min(1, (1 - Math.sqrt(d) / 100 - 0.2) / 0.6));
  }
  const mean = (vectors) => vectors[0].map((_, j) => vectors.reduce((a, v) => a + v[j], 0) / vectors.length);

  /** Một khung hình: mặt duy nhất, đủ to, nằm giữa khung. Trả về { face } hoặc lời nhắc. */
  async function frame(cfg = LIGHT) {
    const res = await human.detect(video, cfg);
    const faces = res.face || [];
    if (faces.length === 0) return { hint: 'Đưa mặt vào giữa khung oval' };
    if (faces.length > 1) return { hint: 'Chỉ một người đứng trước máy' };
    const f = faces[0];
    const [x, , w] = f.box;
    const vw = video.videoWidth || 640;
    if (w < vw * 0.22) return { hint: 'Đứng gần camera hơn' };
    const cx = (x + w / 2) / vw;
    if (cx < 0.3 || cx > 0.7) return { hint: 'Đưa mặt vào giữa khung oval' };
    return { face: f };
  }

  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

  /** Hiện một bước và xem từng khung tới khi done(face) đúng; quá timeout thì trả false (không ném lỗi). */
  async function watch(text, pct, done, timeout, cfg = LIGHT) {
    const deadline = Date.now() + timeout;
    step(text, pct);
    for (;;) {
      if (cancelled) throw new Error('cancel');
      if (Date.now() > deadline) return false;
      const f = await frame(cfg);
      if (!f.face) { step(f.hint); oval?.classList.remove('is-good'); await sleep(60); continue; }
      oval?.classList.add('is-good');
      if (done(f.face)) return true;
      if (stepText.textContent !== text) stepText.textContent = text;
    }
  }

  /**
   * Một lượt thử thách rồi lấy mẫu. base: phần trăm tiến độ đã có; span: phần trăm cho lượt này;
   * pose: 0 nhìn thẳng, -1 hơi nghiêng sang trái, 1 hơi nghiêng sang phải (đăng ký lấy mẫu ở vài góc để chấm công dễ khớp hơn).
   * Trả về { descriptor, antiSpoof, liveness } hoặc ném lỗi (hủy, quá giờ).
   */
  async function challenge(base, span, pose = 0) {
    const pct = (k) => base + (span * k) / 4;
    const eyes = eyeTracker();
    const mouth = mouthTracker();
    const record = (f) => { eyes.add(eyeOpen(f)); mouth.add(mouthOpen(f)); };

    // 1. Nhìn thẳng vài khung: máy biết mức mở mắt, ngậm miệng bình thường của người này
    let good = 0;
    const straight = (f) => { record(f); good = Math.abs(turn(f)) < 0.12 ? good + 1 : 0; return good >= 4; };
    if (!await watch('Nhìn thẳng vào camera', pct(0), straight, 20000)) throw new Error('Chưa thấy bạn nhìn thẳng vào camera. Bạn thử lại.');

    // 2. Nhắm mắt rồi mở ra; 6 giây chưa bắt được thì đổi sang há miệng (vẫn nhận nếu nhắm mắt được)
    const blinked = (f) => { mouth.add(mouthOpen(f)); return eyes.add(eyeOpen(f)); };
    if (!await watch('Nhắm mắt lại rồi mở ra', pct(1), blinked, 6000)) {
      const either = (f) => { const b = eyes.add(eyeOpen(f)); return mouth.add(mouthOpen(f)) || b; };
      if (!await watch('Há miệng', pct(1), either, 14000)) throw new Error('Chưa thấy bạn nhắm mắt hoặc há miệng. Bạn thử lại ở chỗ đủ sáng.');
    }

    // 3. Quay đầu sang hướng ngẫu nhiên
    const dir = Math.random() < 0.5 ? 'left' : 'right';
    good = 0;
    const turned = (f) => { good = (dir === 'left' ? turn(f) > 0.22 : turn(f) < -0.22) ? good + 1 : 0; return good >= 2; };
    if (!await watch(dir === 'left' ? 'Quay đầu sang trái' : 'Quay đầu sang phải', pct(2), turned, 15000)) {
      throw new Error('Chưa thấy bạn quay đầu. Bạn thử lại.');
    }

    // 4. Lấy mẫu
    return capture(pct(3), base + span, pose, eyes);
  }

  /**
   * Lấy mẫu rõ: chỉ nhận khung đúng góc, không ngẩng hay cúi, mắt mở, điểm phát hiện mặt cao và giống các khung trước đó
   * (khung nhòe vì cử động bị bỏ, nhận lại từ đầu). Đủ 5 khung thì lấy trung bình; hết 15 giây mà có từ 3 khung thì dùng 3 khung đó.
   */
  async function capture(from, to, pose, eyes) {
    const want = 5;
    const text = pose === 0 ? 'Nhìn thẳng, giữ yên' : pose < 0 ? 'Hơi nghiêng mặt sang trái, giữ yên' : 'Hơi nghiêng mặt sang phải, giữ yên';
    const inPose = (t) => (pose === 0 ? Math.abs(t) < 0.1 : pose < 0 ? t > 0.05 && t < 0.2 : t < -0.05 && t > -0.2);
    let picks = [];
    const deadline = Date.now() + 15000;
    step(text, from);
    while (picks.length < want) {
      if (cancelled) throw new Error('cancel');
      if (Date.now() > deadline) {
        if (picks.length >= 3) break;
        throw new Error('Chưa lấy được mẫu khuôn mặt rõ. Bạn đứng chỗ đủ sáng, giữ yên mặt rồi thử lại.');
      }
      const f = await frame(FULL);
      if (!f.face) { step(f.hint); oval?.classList.remove('is-good'); picks = []; await sleep(60); continue; }
      oval?.classList.add('is-good');
      const face = f.face;
      const t = turn(face);
      let hint = null;
      if (!inPose(t)) hint = text;
      else if (pitch(face) > 0.35) hint = 'Đừng ngẩng hay cúi đầu, nhìn ngang vào camera';
      else if (!eyes.isOpen(eyeOpen(face))) hint = 'Mở mắt tự nhiên';
      else if ((face.faceScore ?? face.score ?? 1) < 0.7) hint = 'Đứng chỗ đủ sáng, nhìn vào camera';
      else if (!face.embedding || face.embedding.length === 0) hint = text;
      if (hint) { stepText.textContent = hint; continue; }
      const emb = Array.from(face.embedding);
      if (picks.length > 0 && similarity(emb, mean(picks.map((p) => p.embedding))) < 0.7) picks = [];
      picks.push({ embedding: emb, real: face.real, live: face.live });
      stepText.textContent = text;
      progress.value = from + ((to - from) * picks.length) / want;
    }
    step('Đã lấy mẫu', to);
    const descriptor = mean(picks.map((p) => p.embedding));
    const avg = (k) => picks.reduce((a, p) => a + (typeof p[k] === 'number' ? p[k] : 0), 0) / picks.length;
    return { descriptor: descriptor.map((v) => Math.round(v * 1e6) / 1e6), antiSpoof: round4(avg('real')), liveness: round4(avg('live')) };
  }
  const round4 = (v) => Math.round(Math.min(1, Math.max(0, v)) * 10000) / 10000;

  /** Ảnh nhỏ JPEG từ camera (đã lật như gương), giảm chất lượng tới khi không quá maxKb. */
  function snapshot() {
    const c = document.createElement('canvas');
    const vw = video.videoWidth || 640, vh = video.videoHeight || 480;
    c.width = 240; c.height = Math.round((240 * vh) / vw);
    const g = c.getContext('2d');
    g.translate(c.width, 0); g.scale(-1, 1);
    g.drawImage(video, 0, 0, c.width, c.height);
    let q = 0.8, url = c.toDataURL('image/jpeg', q);
    while (url.length * 0.75 > maxKb * 1024 && q > 0.2) { q -= 0.15; url = c.toDataURL('image/jpeg', q); }
    return url;
  }

  async function prepare(name) {
    cancelled = false;
    setWho(name);
    showOnly(camera);
    step('Đang tải mô hình nhận diện…', 0);
    try { await loadModels(); } catch { throw new Error('Không tải được mô hình nhận diện khuôn mặt. Bạn tải lại trang; nếu vẫn lỗi, báo quản lý.'); }
    step('Đang mở camera…', 0);
    await startCamera();
  }

  /** Lỗi trên máy (camera, quá giờ) không tính là lần thử ở máy chủ. */
  function localError(err, retry) {
    stopCamera();
    if (err && err.message === 'cancel') { backToList(); return; }
    showResult('is-reject', 'bi-camera-video-off', 'Chưa chấm được', err && err.message ? err.message : 'Có lỗi trên máy chấm công.', [], { retry });
  }

  $('[data-face-cancel]', root)?.addEventListener('click', () => { cancelled = true; stopCamera(); backToList(); });
  $('[data-result-back]', root)?.addEventListener('click', backToList);

  if (mode === 'punch' || mode === 'mobile') initPunch(); else initEnroll();

  // ---------------------------------------------------------------- chấm công (P12) và chấm trên điện thoại (P9-11)
  // mode 'punch': máy chấm công; chọn tên hoặc bấm "Chấm bằng khuôn mặt" (không chọn tên, SPEC 3.25-07). Gửi không được (mất mạng) thì lưu lần chấm
  // trên máy và gửi bù khi có mạng (SPEC 3.25-08). mode 'mobile': nhân viên đã đăng ký khuôn mặt chấm trên điện thoại đã duyệt, gửi kèm vị trí (SPEC 3.25-05).
  function initPunch() {
    const mobile = mode === 'mobile';
    const urls = mobile
      ? { punch: '/pos/attendance/face/punch', submit: '/pos/attendance/face/submit' }
      : { punch: '/kiosk/attendance/punch', submit: '/kiosk/attendance/submit', identify: '/kiosk/attendance/identify' };
    const queue = mobile ? null : offlineQueue();
    let geo = {};

    async function locate() {
      if (!mobile) return;
      const status = $('[data-geo-status]', root);
      if (status) { status.textContent = 'Đang lấy vị trí…'; status.hidden = false; }
      const pos = window.staffLocate ? await window.staffLocate() : null;
      if (status) status.hidden = true;
      geo = pos ? { lat: pos.lat, lng: pos.lng, accuracy: pos.accuracy } : {};
    }

    function done(r) {
      showResult('is-ok', r.direction === 'IN' ? 'bi-box-arrow-in-right' : 'bi-box-arrow-right', r.message, `${r.name} · ${r.shift}` + (r.note ? `. ${r.note}` : ''));
    }

    async function run() {
      clearTimeout(backTimer);
      try {
        await locate();
        await prepare(person.name);
        const s = await challenge(0, 100);
        const photo = snapshot();
        stopCamera();
        step('Đang kiểm tra…');
        const body = { userId: person.id ?? undefined, descriptor: JSON.stringify(s.descriptor), antiSpoof: s.antiSpoof, liveness: s.liveness, photo, ...geo };
        try {
          done(await ui.api(person.id == null && !mobile ? urls.identify : urls.punch, { method: 'POST', body, silent: true }));
          if (queue) queue.flush();
        } catch (err) {
          const d = err.details || {};
          if (err.code === 'NETWORK' && queue) {
            // Mất mạng: lưu lần chấm trên máy, không báo vào hay ra (UI P12-07)
            const at = queue.add({ userId: person.id, descriptor: body.descriptor, antiSpoof: s.antiSpoof, liveness: s.liveness, photo });
            showResult('is-info', 'bi-cloud-arrow-up', `Đã lưu lần chấm lúc ${at}, máy sẽ gửi khi có mạng`, person.id == null ? 'Máy sẽ nhận ra bạn khi gửi.' : person.name);
          } else if (err.code === 'FACE_NOT_MATCHED' && d.identify) {
            showResult('is-warn', 'bi-person-exclamation', 'Chưa nhận ra bạn', 'Bạn chọn tên của mình để chấm.', d.reasons);
          } else if (err.code === 'FACE_NOT_MATCHED') {
            showResult('is-reject', 'bi-person-x', 'Chưa nhận ra bạn', err.message, d.reasons, { retry: d.attemptsLeft > 0, submit: !!d.canSubmit });
            if (d.canSubmit) $('[data-result-sub]', result).textContent = err.message + ' Lượt chờ duyệt chưa tính là đang làm cho tới khi quản lý duyệt.';
          } else {
            showResult('is-reject', 'bi-exclamation-octagon', 'Chưa chấm được', err.message, d.reasons);
          }
        }
      } catch (err) { localError(err, true); }
    }

    async function submit() {
      clearTimeout(backTimer);
      try {
        await locate();
        await prepare(person.name);
        step('Nhìn vào camera để chụp ảnh gửi quản lý', 50);
        const deadline = Date.now() + 15000;
        for (;;) {
          if (cancelled) throw new Error('cancel');
          if (Date.now() > deadline) throw new Error('Không thấy khuôn mặt trong khung. Bạn thử lại.');
          const f = await frame();
          if (f.face) break;
          step(f.hint);
        }
        const photo = snapshot();
        stopCamera();
        try {
          const r = await ui.api(urls.submit, { method: 'POST', body: { userId: person.id ?? undefined, photo, ...geo }, silent: true });
          showResult('is-warn', 'bi-hourglass-split', r.message, r.note);
        } catch (err) {
          showResult('is-reject', 'bi-exclamation-octagon', 'Chưa gửi được', err.message, (err.details || {}).reasons);
        }
      } catch (err) { localError(err, false); }
    }

    $$('[data-user]', root).forEach((b) => b.addEventListener('click', () => {
      person = { id: b.dataset.user, name: b.dataset.name };
      // Vừa chấm xong (UI P12-05) hoặc còn giữ ca két (UI P12-04): báo ngay, không bắt làm thử thách khuôn mặt rồi mới bị chặn
      if (b.dataset.blocked) {
        setWho(person.name);
        showResult('is-warn', 'bi-info-circle', b.dataset.blockedTitle || 'Chưa chấm được', b.dataset.blocked, b.dataset.blockedHint ? [b.dataset.blockedHint] : []);
        return;
      }
      run();
    }));
    // Không chọn tên (máy chấm công) hoặc chính mình (điện thoại)
    $$('[data-identify], [data-mobile-face]', root).forEach((b) => b.addEventListener('click', () => {
      person = { id: null, name: b.dataset.name || 'Nhìn vào camera' };
      run();
    }));
    $('[data-result-retry]', root)?.addEventListener('click', run);
    $('[data-result-submit]', root)?.addEventListener('click', submit);
  }

  // ---------------------------------------------------------------- lần chấm lưu khi mất mạng (SPEC 3.25-08, UI P12-07)
  function offlineQueue() {
    const KEY = 'fpc-offline-punches';
    const maxQueue = Number(root.dataset.offlineMax || 100);
    const maxHours = Number(root.dataset.offlineHours || 24);
    const banner = $('[data-offline-banner]', root);
    const bannerText = $('[data-offline-text]', root);
    let sending = false;
    let offline = !navigator.onLine;

    const pad = (n) => String(n).padStart(2, '0');
    /** Giờ của máy dạng yyyy-MM-ddTHH:mm:ss (không múi giờ): máy chủ hiệu chỉnh theo độ lệch lúc gửi. */
    const local = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
    const read = () => { try { return JSON.parse(localStorage.getItem(KEY) || '[]'); } catch { return []; } };
    const write = (items) => { try { localStorage.setItem(KEY, JSON.stringify(items)); } catch { /* bộ nhớ đầy: giữ phần đã có */ } };
    /** Bỏ lần chấm cũ hơn maxHours giờ, giữ tối đa maxQueue lần mới nhất. */
    function prune(items) {
      const since = Date.now() - maxHours * 3600 * 1000;
      return items.filter((i) => i.savedAt >= since).slice(-maxQueue);
    }
    const newId = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`);

    function render(text) {
      const n = read().length;
      if (!banner) return;
      if (text) { bannerText.textContent = text; banner.hidden = false; return; }
      banner.hidden = !(offline || n > 0);
      bannerText.textContent = offline ? `Mất mạng – lần chấm được lưu trên máy · ${n} lần chờ gửi` : `${n} lần chấm chờ gửi`;
    }

    async function flush() {
      if (sending) return;
      const items = prune(read());
      write(items);
      if (items.length === 0) { offline = false; render(); return; }
      sending = true;
      render(`Đang gửi ${items.length} lần chấm…`);
      try {
        const r = await ui.api('/kiosk/attendance/sync', { method: 'POST', body: { clientNow: local(new Date()), punches: JSON.stringify(items.map(({ savedAt, ...p }) => p)) }, silent: true });
        const handled = new Set((r.results || []).map((x) => x.id));
        write(read().filter((i) => !handled.has(i.id)));
        offline = false;
        const notes = (r.results || []).filter((x) => x.status !== 'RECORDED').map((x) => x.message);
        if (notes.length) ui.toast.warning('Lần chấm gửi bù cần xem lại: ' + notes.join(' '));
        else if (handled.size) ui.toast.success(`Đã gửi ${handled.size} lần chấm lưu lúc mất mạng.`);
      } catch (err) {
        if (err.code === 'NETWORK') offline = true;
        else ui.toast.error(err.message);
      } finally {
        sending = false;
        render();
      }
    }

    window.addEventListener('online', () => { offline = false; flush(); });
    window.addEventListener('offline', () => { offline = true; render(); });
    setInterval(() => { if (read().length) flush(); }, 30000);
    render();
    if (read().length && navigator.onLine) flush();

    return {
      get offline() { return offline; },
      /** Lưu một lần chấm; trả về giờ chấm HH:mm. */
      add(p) {
        offline = true;
        const now = new Date();
        write(prune([...read(), { id: newId(), ...p, clientAt: local(now), savedAt: now.getTime() }]));
        render();
        return `${pad(now.getHours())}:${pad(now.getMinutes())}`;
      },
      flush,
    };
  }

  // ---------------------------------------------------------------- đăng ký khuôn mặt (P13)
  function initEnroll() {
    const need = Number(root.dataset.samples || 3);
    const consentBox = $('[data-enroll-consent]', root);
    const agree = $('[data-enroll-agree]', root);
    const agreeError = $('[data-consent-error]', root);
    const dots = $$('[data-face-dot]', root);

    $$('[data-user]', root).forEach((b) => b.addEventListener('click', () => {
      person = { id: b.dataset.user, name: b.dataset.name };
      setWho(person.name);
      agree.checked = false;
      agreeError.hidden = true;
      agree.classList.remove('is-invalid');
      showOnly(consentBox);
      consentBox.scrollIntoView({ block: 'start' });
    }));
    $('[data-enroll-back]', root)?.addEventListener('click', backToList);
    agree.addEventListener('change', () => { agreeError.hidden = true; agree.classList.remove('is-invalid'); });

    async function run() {
      // Máy chủ kiểm lại ô đồng ý; ở đây nhắc ngay để không phải lấy mẫu rồi mới biết
      if (!agree.checked) { agreeError.hidden = false; agree.classList.add('is-invalid'); agree.focus(); return; }
      dots.forEach((d) => d.classList.remove('is-done'));
      try {
        await prepare(person.name);
        const samples = [];
        let photo = null;
        for (let i = 0; i < need; i++) {
          // Mẫu 1 nhìn thẳng, các mẫu sau hơi nghiêng sang trái, phải: chấm công đứng hơi lệch vẫn khớp
          const s = await challenge((100 * i) / need, 100 / need, i === 0 ? 0 : i % 2 === 1 ? -1 : 1);
          if (i === 0) photo = snapshot();
          samples.push(s);
          dots[i]?.classList.add('is-done');
          if (i < need - 1) { step(`Đã lấy mẫu ${i + 1}/${need}. Chuẩn bị mẫu tiếp theo`); await sleep(1200); }
        }
        stopCamera();
        step('Đang lưu…', 100);
        try {
          const r = await ui.api('/kiosk/attendance/enroll', { method: 'POST', body: { userId: person.id, consent: true, samples: JSON.stringify(samples), photo }, silent: true });
          showResult('is-ok', 'bi-person-check', r.message, 'Từ giờ nhân viên này chấm công tại máy chấm công của rạp.');
        } catch (err) {
          const d = err.details || {};
          const reasons = d.reasons || (d.consent ? [d.consent] : []);
          showResult('is-reject', 'bi-exclamation-octagon', 'Chưa đăng ký được', err.code === 'FACE_NOT_ALLOWED' ? 'Bạn xem lý do rồi bấm Làm lại.' : err.message, reasons, { retry: true });
        }
      } catch (err) { localError(err, true); }
    }
    $('[data-enroll-start]', root)?.addEventListener('click', run);
    $('[data-result-retry]', root)?.addEventListener('click', run);
  }
}
