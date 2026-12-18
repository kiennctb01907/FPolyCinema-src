/* faq.js – câu hỏi thường gặp C11-02 (SPEC 3.22-18): lọc câu hỏi ngay trên trình duyệt theo từ khóa (không phân biệt hoa thường và dấu),
   ẩn nhóm không còn câu nào, mở sẵn câu khớp; không câu nào khớp thì hiện "Không tìm thấy câu hỏi phù hợp". */
(function () {
  'use strict';
  const input = document.querySelector('[data-faq-search]');
  const root = document.querySelector('[data-faq]');
  if (!input || !root) return;
  const norm = (s) => s.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/\s+/g, ' ').trim();
  const items = Array.from(root.querySelectorAll('[data-faq-item]')).map((el) => ({ el, text: norm(el.textContent || '') }));
  const groups = Array.from(root.querySelectorAll('[data-faq-group]'));
  const empty = root.querySelector('[data-faq-empty]');
  let t;
  const apply = () => {
    const words = norm(input.value).split(' ').filter(Boolean);
    let shown = 0;
    items.forEach((it) => {
      const ok = words.every((w) => it.text.includes(w));
      it.el.hidden = !ok;
      if (ok) shown++;
      if (words.length > 0) it.el.open = ok;
    });
    groups.forEach((g) => { g.hidden = !g.querySelector('[data-faq-item]:not([hidden])'); });
    if (empty) empty.hidden = shown > 0;
  };
  input.addEventListener('input', () => { clearTimeout(t); t = setTimeout(apply, 150); });
  input.addEventListener('search', apply);
})();
