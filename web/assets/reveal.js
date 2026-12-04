const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

if ("IntersectionObserver" in window && !reducedMotion.matches) {
  const observer = new IntersectionObserver((entries) => {
    for (const entry of entries) {
      if (entry.isIntersecting) {
        entry.target.classList.remove("awaiting-reveal");
        observer.unobserve(entry.target);
      }
    }
  }, { threshold: 0.1 });

  for (const card of document.querySelectorAll(".grid > .card")) {
    if (card.getBoundingClientRect().top >= window.innerHeight) {
      card.classList.add("awaiting-reveal");
      observer.observe(card);
    }
  }
}
