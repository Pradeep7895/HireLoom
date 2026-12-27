// HireLoom — shared frontend behaviors (Warm Charcoal & Amber Gold Theme).
(function () {
    "use strict";

    function applyTheme(theme) {
        var next = theme === "light" ? "light" : "dark";
        document.documentElement.setAttribute("data-theme", next);
        document.documentElement.setAttribute("data-bs-theme", next);
        localStorage.setItem("ira-theme-v2", next);

        document.querySelectorAll(".ira-theme-toggle").forEach(function (btn) {
            var icon = btn.querySelector("i");
            if (icon) {
                icon.className = next === "dark" ? "fa-solid fa-sun" : "fa-solid fa-moon";
            }
            btn.setAttribute("title", next === "dark" ? "Switch to warm light mode" : "Switch to charcoal dark mode");
            btn.setAttribute("aria-label", next === "dark" ? "Switch to warm light mode" : "Switch to charcoal dark mode");
        });

        // Update Chart.js defaults & redraw existing charts on live theme switch
        if (window.Chart) {
            var isDark = next === "dark";
            var tickColor = isDark ? "#a89f91" : "#6c6052";
            var gridColor = isDark ? "rgba(231,201,152,0.1)" : "rgba(31,26,20,0.08)";
            window.Chart.defaults.color = tickColor;
            window.Chart.defaults.borderColor = gridColor;
            if (window.Chart.instances) {
                Object.values(window.Chart.instances).forEach(function (chart) {
                    if (chart.options && chart.options.scales) {
                        Object.values(chart.options.scales).forEach(function (axis) {
                            if (axis.ticks) axis.ticks.color = tickColor;
                            if (axis.grid) axis.grid.color = gridColor;
                        });
                    }
                    chart.update("none");
                });
            }
        }
    }

    window.iraToggleTheme = function () {
        var current = document.documentElement.getAttribute("data-theme") || "dark";
        applyTheme(current === "dark" ? "light" : "dark");
    };

    document.addEventListener("DOMContentLoaded", function () {
        // Sync theme toggle icon & Chart.js defaults on load
        applyTheme(document.documentElement.getAttribute("data-theme") || localStorage.getItem("ira-theme-v2") || "dark");

        document.querySelectorAll(".ira-theme-toggle").forEach(function (btn) {
            btn.addEventListener("click", window.iraToggleTheme);
        });

        // ----- Collapsible sidebar -----
        var shell = document.querySelector(".ira-shell");
        var toggle = document.querySelector(".ira-sidebar-toggle");
        if (shell && toggle) {
            if (window.innerWidth <= 991) {
                // Start collapsed on mobile so the very first tap opens the drawer cleanly
                shell.classList.add("sidebar-collapsed");
            } else if (localStorage.getItem("ira-sidebar-collapsed") === "1") {
                shell.classList.add("sidebar-collapsed");
            }
            toggle.addEventListener("click", function () {
                shell.classList.toggle("sidebar-collapsed");
                if (window.innerWidth > 991) {
                    localStorage.setItem("ira-sidebar-collapsed", shell.classList.contains("sidebar-collapsed") ? "1" : "0");
                }
            });
        }

        // ----- Active sidebar link highlighting -----
        var currentPath = window.location.pathname.toLowerCase().replace(/\/+$/, "") || "/";
        var bestLink = null;
        var bestLen = -1;
        document.querySelectorAll(".ira-sidebar .ira-nav-link").forEach(function (link) {
            var href = link.getAttribute("href");
            if (!href) return;
            var linkPath = href.toLowerCase().split("?")[0].replace(/\/+$/, "") || "/";
            var matches = (linkPath === "/" && currentPath === "/")
                || (linkPath !== "/" && (currentPath === linkPath || currentPath.indexOf(linkPath + "/") === 0));
            if (matches && linkPath.length > bestLen) {
                bestLink = link;
                bestLen = linkPath.length;
            }
        });
        if (bestLink) {
            bestLink.classList.add("active");
        }

        // ----- Password visibility toggles -----
        document.querySelectorAll("[data-toggle-password]").forEach(function (btn) {
            btn.addEventListener("click", function () {
                var target = document.querySelector(btn.getAttribute("data-toggle-password"));
                if (!target) return;
                var showing = target.type === "text";
                target.type = showing ? "password" : "text";
                var icon = btn.querySelector("i");
                if (icon) icon.className = showing ? "fa-regular fa-eye" : "fa-regular fa-eye-slash";
            });
        });

        // ----- Auto-dismiss toasts & success/info alerts -----
        document.querySelectorAll(".ira-toast[data-autohide='true'], .alert-success, .alert-info").forEach(function (el) {
            setTimeout(function () {
                el.style.transition = "opacity 0.4s ease, transform 0.4s ease";
                el.style.opacity = "0";
                el.style.transform = "translateY(-4px)";
                setTimeout(function () { el.remove(); }, 420);
            }, 4600);
        });

        // ----- Submit spinner: any form with data-ira-spinner -----
        document.querySelectorAll("form[data-ira-spinner]").forEach(function (form) {
            form.addEventListener("submit", function () {
                var btn = form.querySelector('button[type="submit"]');
                if (!btn || btn.disabled) return;
                btn.dataset.originalHtml = btn.innerHTML;
                btn.disabled = true;
                btn.innerHTML = '<span class="ira-btn-spinner"></span>' + (btn.dataset.loadingText || "Working…");
            });
        });

        // ----- Staggered fade-in -----
        document.querySelectorAll(".ira-fade-in").forEach(function (el, i) {
            el.style.animationDelay = Math.min(i * 32, 240) + "ms";
        });
    });

    // ----- Drag & drop upload zone helper -----
    window.iraInitDropzone = function (zoneId, inputId, listId) {
        var zone = document.getElementById(zoneId);
        var input = document.getElementById(inputId);
        var list = listId ? document.getElementById(listId) : null;
        if (!zone || !input) return;

        function renderFileList(files) {
            if (!list) return;
            list.innerHTML = "";
            Array.from(files).forEach(function (f) {
                var li = document.createElement("li");
                li.className = "list-group-item d-flex justify-content-between align-items-center";
                var nameWrap = document.createElement("span");
                var icon = document.createElement("i");
                icon.className = "fa-regular fa-file-lines me-2 text-primary";
                nameWrap.appendChild(icon);
                nameWrap.appendChild(document.createTextNode(f.name));
                var badge = document.createElement("span");
                badge.className = "badge bg-light text-dark border";
                badge.textContent = Math.max(1, Math.round(f.size / 1024)) + " KB";
                li.appendChild(nameWrap);
                li.appendChild(badge);
                list.appendChild(li);
            });
        }

        zone.addEventListener("click", function () { input.click(); });
        input.addEventListener("change", function () { renderFileList(input.files); });

        ["dragenter", "dragover"].forEach(function (evt) {
            zone.addEventListener(evt, function (e) { e.preventDefault(); zone.classList.add("dragover"); });
        });
        ["dragleave", "drop"].forEach(function (evt) {
            zone.addEventListener(evt, function (e) { e.preventDefault(); zone.classList.remove("dragover"); });
        });
        zone.addEventListener("drop", function (e) {
            if (e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files.length) {
                input.files = e.dataTransfer.files;
                renderFileList(input.files);
            }
        });
    };

    // ----- Simple client-side table/card filter -----
    window.iraInitFilter = function (inputId, itemSelector, textSelector) {
        var input = document.getElementById(inputId);
        if (!input) return;
        input.addEventListener("input", function () {
            var q = input.value.trim().toLowerCase();
            document.querySelectorAll(itemSelector).forEach(function (item) {
                var target = textSelector ? item.querySelector(textSelector) : item;
                var text = (target ? target.textContent : "").toLowerCase();
                item.style.display = !q || text.indexOf(q) > -1 ? "" : "none";
            });
        });
    };
})();
