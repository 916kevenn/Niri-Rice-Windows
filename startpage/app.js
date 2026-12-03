(function () {
  const USER_NAME = "Kevenn";
  const STORAGE_KEY = "noctalia_startpage_links_v1";

  const DEFAULT_LINKS = [
    { name: "YouTube", url: "https://www.youtube.com" },
    { name: "GitHub", url: "https://github.com" },
    { name: "Reddit", url: "https://www.reddit.com" },
    { name: "AniList", url: "https://anilist.co" },
    { name: "Gmail", url: "https://mail.google.com" }
  ];

  // 1. Apply dynamic wallpaper & theme exported by WallpaperSelector (theme.js)
  const theme = window.NOCTALIA_THEME || {};
  const root = document.documentElement.style;
  if (theme.accentPrimary) root.setProperty("--accent-primary", theme.accentPrimary);
  if (theme.accentSecondary) root.setProperty("--accent-secondary", theme.accentSecondary);
  if (theme.bgBase) root.setProperty("--bg-base", theme.bgBase);
  if (theme.bgSurface) root.setProperty("--bg-surface", theme.bgSurface);
  if (theme.textPrimary) root.setProperty("--text-primary", theme.textPrimary);
  if (theme.textMuted) root.setProperty("--text-muted", theme.textMuted);
  if (theme.textDark) root.setProperty("--text-dark", theme.textDark);

  const bgImg = document.getElementById("bg-img");
  const bgVideo = document.getElementById("bg-video");
  const hasRuntimeUrl = (typeof chrome !== "undefined" && chrome.runtime && chrome.runtime.getURL);

  if (bgImg) {
    bgImg.src = hasRuntimeUrl ? chrome.runtime.getURL("wallpaper.jpg") : (theme.wallpaperUrl || "wallpaper.jpg");
    bgImg.onerror = function () { bgImg.style.display = "none"; };
  }

  if (bgVideo && theme.wallpaperVideo) {
    const cleanFile = theme.wallpaperVideo.split("?")[0];
    bgVideo.src = hasRuntimeUrl ? chrome.runtime.getURL(cleanFile) : theme.wallpaperVideo;
    bgVideo.onloadeddata = function () {
      bgVideo.style.display = "block";
      bgVideo.play().catch(function () {});
    };
    bgVideo.onerror = function () {
      bgVideo.style.display = "none";
    };
  }

  // 2. Dynamic time-of-day greeting
  function updateGreeting() {
    const h = new Date().getHours();
    let part = "Good evening";
    if (h >= 5 && h < 12) part = "Good morning";
    else if (h >= 12 && h < 18) part = "Good afternoon";
    document.getElementById("greeting").textContent = part + ", " + USER_NAME + ".";
  }
  updateGreeting();
  setInterval(updateGreeting, 60000);

  // 3. Search bar (direct URL or Google search)
  const searchForm = document.getElementById("search-form");
  const searchInput = document.getElementById("search-input");
  searchForm.addEventListener("submit", function (e) {
    e.preventDefault();
    const q = searchInput.value.trim();
    if (!q) return;
    const looksLikeUrl = /^(https?:\/\/)/i.test(q) || (!q.includes(" ") && q.includes("."));
    if (looksLikeUrl) {
      window.location.href = /^https?:\/\//i.test(q) ? q : "https://" + q;
    } else {
      window.location.href = "https://www.google.com/search?q=" + encodeURIComponent(q);
    }
  });

  document.addEventListener("keydown", function (e) {
    if (document.getElementById("modal-backdrop").classList.contains("open")) return;
    if (document.activeElement !== searchInput && e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey) {
      searchInput.focus();
    }
  });

  // 4. Quick Links (persisted in localStorage)
  function loadLinks() {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed) && parsed.length > 0) return parsed;
      }
    } catch (e) {}
    return DEFAULT_LINKS;
  }

  function iconSvg(name) {
    const n = name.toLowerCase();
    if (n.includes("youtube")) return '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M23.5 6.2a3 3 0 0 0-2.1-2.1C19.5 3.5 12 3.5 12 3.5s-7.5 0-9.4.6A3 3 0 0 0 .5 6.2 31.4 31.4 0 0 0 0 12a31.4 31.4 0 0 0 .5 5.8 3 3 0 0 0 2.1 2.1c1.9.6 9.4.6 9.4.6s7.5 0 9.4-.6a3 3 0 0 0 2.1-2.1A31.4 31.4 0 0 0 24 12a31.4 31.4 0 0 0-.5-5.8zM9.6 15.6V8.4l6.3 3.6-6.3 3.6z"/></svg>';
    if (n.includes("github")) return '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M12 .5A12 12 0 0 0 8.2 23.9c.6.1.8-.3.8-.6v-2.2c-3.3.7-4-1.6-4-1.6-.5-1.4-1.3-1.8-1.3-1.8-1.1-.7.1-.7.1-.7 1.2.1 1.8 1.2 1.8 1.2 1.1 1.8 2.8 1.3 3.5 1 .1-.8.4-1.3.8-1.6-2.7-.3-5.5-1.3-5.5-6 0-1.3.5-2.4 1.2-3.2-.1-.3-.5-1.5.1-3.2 0 0 1-.3 3.3 1.2a11.5 11.5 0 0 1 6 0C17.3 4.7 18.3 5 18.3 5c.6 1.7.2 2.9.1 3.2.8.8 1.2 1.9 1.2 3.2 0 4.7-2.8 5.7-5.5 6 .4.4.8 1.1.8 2.2v3.3c0 .3.2.7.8.6A12 12 0 0 0 12 .5z"/></svg>';
    if (n.includes("mail") || n.includes("outlook")) return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2"><rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-10 7L2 7"/></svg>';
    return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2"><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"/></svg>';
  }

  function renderLinks() {
    const container = document.getElementById("links");
    container.innerHTML = "";
    const items = loadLinks();
    items.forEach(function (item, idx) {
      const a = document.createElement("a");
      a.className = "link-pill" + (idx === 0 ? " featured" : "");
      a.href = item.url;
      a.innerHTML = iconSvg(item.name) + "<span>" + item.name.replace(/</g, "&lt;") + "</span>";
      container.appendChild(a);
    });
  }
  renderLinks();

  // Modal editor
  const backdrop = document.getElementById("modal-backdrop");
  const editor = document.getElementById("links-editor");
  document.getElementById("edit-btn").addEventListener("click", function () {
    editor.value = loadLinks().map(function (l) { return l.name + " | " + l.url; }).join("\n");
    backdrop.classList.add("open");
  });
  document.getElementById("cancel-modal").addEventListener("click", function () {
    backdrop.classList.remove("open");
  });
  document.getElementById("save-modal").addEventListener("click", function () {
    const lines = editor.value.split("\n").map(function (s) { return s.trim(); }).filter(Boolean);
    const parsed = [];
    lines.forEach(function (line) {
      const parts = line.split("|");
      if (parts.length >= 2) {
        const name = parts[0].trim();
        let url = parts.slice(1).join("|").trim();
        if (!/^https?:\/\//i.test(url)) url = "https://" + url;
        if (name && url) parsed.push({ name: name, url: url });
      }
    });
    if (parsed.length > 0) {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(parsed));
      renderLinks();
    }
    backdrop.classList.remove("open");
  });

  // 5. Live Weather Pill (zero API key, cached for 15 minutes)
  const weatherEl = document.getElementById("weather-pill");
  function loadWeather(force) {
    try {
      const cached = JSON.parse(localStorage.getItem("noctalia_weather_v1") || "null");
      if (!force && cached && (Date.now() - cached.ts) < 15 * 60 * 1000) {
        weatherEl.textContent = cached.text;
        return;
      }
    } catch (e) {}

    fetch("https://wttr.in/?format=%t")
      .then(function (r) { return r.text(); })
      .then(function (t) {
        const clean = t.trim().replace("+", "");
        if (clean && clean.length <= 10) {
          const label = "☁ " + clean;
          weatherEl.textContent = label;
          localStorage.setItem("noctalia_weather_v1", JSON.stringify({ text: label, ts: Date.now() }));
        }
      })
      .catch(function () {
        weatherEl.textContent = "☁ --°C";
      });
  }
  weatherEl.addEventListener("click", function () { loadWeather(true); });
  loadWeather(false);
})();
