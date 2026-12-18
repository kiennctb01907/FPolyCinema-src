/* movies.js – danh sách phim C8 (SPEC 3.22-03, UI C8-01): segmented định dạng ghi vào ô ẩn "format" rồi lọc lại;
   "Xóa bộ lọc" bỏ cả định dạng; nút "Xóa bộ lọc" chỉ hiện khi đang lọc. Tìm, thể loại, nhãn tuổi do bộ lọc chung (ui.js, form[data-filter]) xử lý. */
(function () {
  'use strict';
  const form = document.querySelector('[data-movie-filter]');
  if (!form) return;
  const format = form.querySelector('[data-movie-format]');
  const clear = form.querySelector('[data-filter-clear]');
  const segs = Array.from(form.querySelectorAll('[data-format]'));
  const setFormat = (value) => {
    format.value = value;
    segs.forEach((b) => { const on = b.dataset.format === value; b.classList.toggle('is-active', on); b.setAttribute('aria-pressed', on ? 'true' : 'false'); });
  };
  const filtering = () => ['q', 'genre', 'age', 'format'].some((n) => (form.elements[n]?.value || '').trim() !== '');
  const syncClear = () => { if (clear) clear.hidden = !filtering(); };
  segs.forEach((b) => b.addEventListener('click', () => {
    if (format.value === b.dataset.format) return;
    setFormat(b.dataset.format);
    syncClear();
    form.requestSubmit();
  }));
  // Chạy trước bộ lọc chung (pha capture) để định dạng đã được bỏ khi bộ lọc chung dựng lại đường dẫn
  form.addEventListener('click', (e) => { if (e.target.closest('[data-filter-clear]')) { setFormat(''); if (clear) clear.hidden = true; } }, true);
  // Nút X trong ô tìm xóa chữ mà không phát sự kiện input lên form: đo lại sau khi bộ lọc chung xử lý (pha nổi bọt)
  form.addEventListener('click', (e) => { if (e.target.closest('.btn-clear')) syncClear(); });
  form.addEventListener('input', syncClear);
  form.addEventListener('change', syncClear);
})();
