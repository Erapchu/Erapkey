for (const step of document.querySelectorAll(".vault-step")) {
  const summary = step.querySelector("summary");

  summary.addEventListener("pointerenter", (event) => {
    if (event.pointerType !== "mouse" || step.open) return;
    step.dataset.peek = "";
    step.open = true;
  });

  summary.addEventListener("pointerleave", () => {
    if (!step.hasAttribute("data-peek")) return;
    step.removeAttribute("data-peek");
    step.open = false;
  });

  summary.addEventListener("click", (event) => {
    if (!step.hasAttribute("data-peek")) return;
    event.preventDefault();
    step.removeAttribute("data-peek");
  });
}

if ("IntersectionObserver" in window) {
  const observer = new IntersectionObserver((entries) => {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      entry.target.classList.add("vault-diagram-visible");
      observer.unobserve(entry.target);
    }
  }, { threshold: 0.18 });

  for (const diagram of document.querySelectorAll(".vault-diagram")) observer.observe(diagram);
}
