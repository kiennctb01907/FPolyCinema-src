// Hero xoay vòng ở trang chủ (UI C1-02): chấm và mũi tên chuyển phim, phím ← → khi focus trong hero,
// tự chuyển sau 7 giây; dừng khi rê chuột, khi focus bên trong hoặc khi tab bị ẩn; không tự chuyển khi người dùng bật giảm chuyển động.
// Nút "Xem trailer" của từng phim mở hộp thoại chung (như UI C2-14): gắn iframe khi mở, gỡ khi đóng để dừng phát.
(() => {
  "use strict";
  const hero = document.querySelector("[data-hero]");
  if (!hero) return;
  const slides = [...hero.querySelectorAll("[data-hero-slide]")];
  const dots = [...hero.querySelectorAll("[data-hero-go]")];
  const INTERVAL = 7000;
  let index = 0;
  let timer = 0;

  const show = (next) => {
    index = (next + slides.length) % slides.length;
    slides.forEach((s, i) => {
      const on = i === index;
      s.classList.toggle("is-active", on);
      s.setAttribute("aria-hidden", on ? "false" : "true");
      s.querySelectorAll("a.btn, button.btn").forEach((el) => { if (on) el.removeAttribute("tabindex"); else el.setAttribute("tabindex", "-1"); });
    });
    dots.forEach((d, i) => {
      d.classList.toggle("is-active", i === index);
      d.setAttribute("aria-selected", i === index ? "true" : "false");
    });
  };

  const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  const stop = () => { clearInterval(timer); timer = 0; hero.classList.remove("is-playing"); };
  const play = () => {
    if (reduced || slides.length < 2 || timer) return;
    hero.classList.add("is-playing");
    timer = setInterval(() => show(index + 1), INTERVAL);
  };

  hero.addEventListener("click", (e) => {
    const go = e.target.closest("[data-hero-go]");
    const step = e.target.closest("[data-hero-step]");
    if (go) show(Number(go.dataset.heroGo));
    else if (step) show(index + Number(step.dataset.heroStep));
    else return;
    stop();
  });
  hero.addEventListener("keydown", (e) => {
    if (slides.length < 2 || (e.key !== "ArrowLeft" && e.key !== "ArrowRight")) return;
    if (e.target.closest("input, select, textarea")) return;
    e.preventDefault();
    show(index + (e.key === "ArrowRight" ? 1 : -1));
    hero.querySelector(".home-hero-dot.is-active")?.focus();
  });
  hero.addEventListener("mouseenter", stop);
  hero.addEventListener("mouseleave", () => { if (!hero.contains(document.activeElement)) play(); });
  hero.addEventListener("focusin", stop);
  hero.addEventListener("focusout", (e) => { if (!hero.contains(e.relatedTarget)) play(); });
  document.addEventListener("visibilitychange", () => (document.hidden ? stop() : play()));
  play();

  // ------------------------------------------------------------ trailer trong hộp thoại
  const host = document.getElementById("trailer-modal");
  if (!host || !window.bootstrap) return;
  const frame = host.querySelector("[data-trailer-frame]");
  const heading = host.querySelector("[data-trailer-heading]");
  const modal = bootstrap.Modal.getOrCreateInstance(host);
  let opener = null;
  hero.addEventListener("click", (e) => {
    const btn = e.target.closest("[data-trailer]");
    if (!btn) return;
    opener = btn;
    heading.textContent = btn.dataset.trailerTitle;
    frame.title = btn.dataset.trailerTitle;
    frame.src = btn.dataset.trailer;
    stop();
    modal.show();
  });
  host.addEventListener("hidden.bs.modal", () => { frame.removeAttribute("src"); opener?.focus(); });
})();
