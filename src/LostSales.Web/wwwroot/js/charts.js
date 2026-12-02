// Lightweight chart interaction layer: tooltips, line-chart crosshair, store map.
// Event delegation on document, so it keeps working when Blazor re-renders the DOM.
(() => {
  const tip = () => document.getElementById("lsr-tooltip");

  function show(evt, title, value, key) {
    const t = tip();
    if (!t) return;
    t.replaceChildren();
    const row = document.createElement("div");
    row.className = "tt-row";
    if (key) { const k = document.createElement("span"); k.className = "tt-key"; row.appendChild(k); }
    const v = document.createElement("span");
    v.className = "tt-value";
    v.textContent = value;                 // untrusted text -> textContent only
    row.appendChild(v);
    const l = document.createElement("div");
    l.className = "tt-label";
    l.textContent = title;
    t.append(row, l);
    t.hidden = false;
    place(evt);
  }

  function place(evt) {
    const t = tip();
    if (!t || t.hidden) return;
    const pad = 14, w = t.offsetWidth, h = t.offsetHeight;
    let x = evt.clientX + pad, y = evt.clientY + pad;
    if (x + w > window.innerWidth - 8) x = evt.clientX - w - pad;
    if (y + h > window.innerHeight - 8) y = evt.clientY - h - pad;
    t.style.left = x + "px";
    t.style.top = y + "px";
  }

  function hide() { const t = tip(); if (t) t.hidden = true; }

  // Bars, cells, segments: the mark (or its row) carries data-tip / data-tip-value
  document.addEventListener("pointermove", (evt) => {
    const line = evt.target.closest?.("[data-line]");
    if (line) { crosshair(evt, line); return; }

    const el = evt.target.closest?.("[data-tip]");
    if (el) show(evt, el.dataset.tip, el.dataset.tipValue ?? "", false);
    else hide();
  });
  document.addEventListener("pointerleave", hide, true);
  document.addEventListener("focusin", (evt) => {
    const el = evt.target.closest?.("[data-tip]");
    if (!el) return;
    const r = el.getBoundingClientRect();
    show({ clientX: r.right, clientY: r.top }, el.dataset.tip, el.dataset.tipValue ?? "", false);
  });
  document.addEventListener("focusout", hide);

  // Line chart: snap a vertical hairline to the nearest X and show every value at that X
  function crosshair(evt, svgWrap) {
    const svg = svgWrap.querySelector("svg");
    const points = JSON.parse(svgWrap.dataset.line);
    if (!svg || !points.length) return;
    const box = svg.getBoundingClientRect();
    const vb = svg.viewBox.baseVal;
    const x = (evt.clientX - box.left) * (vb.width / box.width);
    let best = points[0];
    for (const p of points) if (Math.abs(p.x - x) < Math.abs(best.x - x)) best = p;

    const ch = svg.querySelector(".crosshair");
    const dot = svg.querySelector(".hover-dot");
    if (ch) { ch.setAttribute("x1", best.x); ch.setAttribute("x2", best.x); ch.style.display = ""; }
    if (dot) { dot.setAttribute("cx", best.x); dot.setAttribute("cy", best.y); dot.style.display = ""; }
    show(evt, best.label, best.value, true);
  }
  document.addEventListener("pointerout", (evt) => {
    const wrap = evt.target.closest?.("[data-line]");
    if (wrap && !wrap.contains(evt.relatedTarget)) {
      wrap.querySelectorAll(".crosshair, .hover-dot").forEach((e) => (e.style.display = "none"));
      hide();
    }
  });

  // ---------- Theme toggle (light default, dark opt-in, remembered per browser) ----------
  window.lsrTheme = {
    toggle() {
      const dark = document.documentElement.dataset.theme !== "dark";
      if (dark) document.documentElement.dataset.theme = "dark";
      else delete document.documentElement.dataset.theme;
      localStorage.setItem("lsr-theme", dark ? "dark" : "light");
    },
  };

  // ---------- Store map (Leaflet) ----------
  const maps = {};
  window.lsrMap = {
    render(elementId, stores) {
      const el = document.getElementById(elementId);
      if (!el || typeof L === "undefined") return;
      if (maps[elementId]) { maps[elementId].remove(); delete maps[elementId]; }

      const map = L.map(el, { zoomControl: true, scrollWheelZoom: false, attributionControl: true });
      maps[elementId] = map;
      // Keyless OpenStreetMap tiles; desaturated in CSS (.map .leaflet-tile-pane) so the data stays the loudest layer
      L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        maxZoom: 10,
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
      }).addTo(map);

      const max = Math.max(...stores.map((s) => s.lost), 1);
      const color = getComputedStyle(document.documentElement).getPropertyValue("--series-1").trim() || "#257de0";
      const surface = getComputedStyle(document.documentElement).getPropertyValue("--surface").trim() || "#fff";
      const bounds = [];

      for (const s of stores) {
        const radius = 6 + 22 * Math.sqrt(s.lost / max);    // area ~ value
        const marker = L.circleMarker([s.lat, s.lon], {
          radius, color: surface, weight: 2, fillColor: color, fillOpacity: Math.min(0.85, 0.35 + 0.5 * (s.share / 30)),
        }).addTo(map);
        const tt = document.createElement("div");
        const b = document.createElement("strong"); b.textContent = s.name;
        const v = document.createElement("div"); v.textContent = `${s.lostText} kaçan ciro`;
        const p = document.createElement("div"); p.textContent = `Gerçek talebin ${s.shareText}'i karşılanamadı`;
        tt.append(b, v, p);
        marker.bindTooltip(tt, { direction: "top", offset: [0, -radius] });
        if (s.inBounds) bounds.push([s.lat, s.lon]);
      }
      if (bounds.length) map.fitBounds(bounds, { padding: [30, 30], maxZoom: 7 });
      else map.setView([39, 35], 5);
    },
  };
})();
