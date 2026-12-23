window.dtBridge = {
    _previewKeyHandler: null,

    copyText: async function (text) {
        if (navigator.clipboard && navigator.clipboard.writeText) {
            await navigator.clipboard.writeText(text || "");
            return;
        }
        const ta = document.createElement("textarea");
        ta.value = text || "";
        ta.style.position = "fixed";
        ta.style.opacity = "0";
        document.body.appendChild(ta);
        ta.select();
        document.execCommand("copy");
        document.body.removeChild(ta);
    },

    attachPreviewKeys: function (dotNetRef) {
        this.detachPreviewKeys();
        const handledKeys = new Set([
            "ArrowLeft", "ArrowRight",
            "f", "F", "n", "N", "x", "X", "Delete",
            "z", "Z", "c", "C",
            "1", "2", "3", "4", "5",
            "Escape"
        ]);

        this._previewKeyHandler = function (e) {
            if (e.ctrlKey || e.metaKey || e.altKey) return;
            const target = e.target;
            if (target && (target.tagName === "INPUT" || target.tagName === "TEXTAREA" || target.tagName === "SELECT" || target.isContentEditable)) {
                return;
            }
            if (!handledKeys.has(e.key)) return;

            e.preventDefault();
            e.stopPropagation();
            dotNetRef.invokeMethodAsync("OnPreviewKeyDown", e.key);
        };

        window.addEventListener("keydown", this._previewKeyHandler, true);
    },

    detachPreviewKeys: function () {
        if (this._previewKeyHandler) {
            window.removeEventListener("keydown", this._previewKeyHandler, true);
            this._previewKeyHandler = null;
        }
    },

    onThumbLoad: function (img) {
        if (!img) return;
        img.classList.add("is-loaded");
        const card = img.closest(".dt-thumb-card");
        if (card) {
            card.classList.remove("thumb-error");
            card.classList.add("thumb-loaded");
        }
    },

    onThumbError: function (img) {
        if (!img) return;
        img.classList.add("is-error");
        const card = img.closest(".dt-thumb-card");
        if (card) {
            card.classList.remove("thumb-loaded");
            card.classList.add("thumb-error");
        }
    },

    syncLoadedThumbs: function () {
        const imgs = document.querySelectorAll(".dt-thumb-img:not(.is-loaded):not(.is-error)");
        for (let i = 0; i < imgs.length; i++) {
            const img = imgs[i];
            // Only mark loaded when naturalWidth > 0; never mark error here because off-screen
            // loading="lazy" images report complete===true && naturalWidth===0 before fetching.
            if (img.complete && img.naturalWidth > 0) {
                this.onThumbLoad(img);
            }
        }
    },

    scrollToTop: function (element) {
        if (element && typeof element.scrollTop === "number") {
            element.scrollTop = 0;
        }
    },

    showShutdownScreen: function (title, message) {
        const existing = document.getElementById("dd-shutdown-overlay");
        if (existing) {
            existing.remove();
        }

        const overlay = document.createElement("div");
        overlay.id = "dd-shutdown-overlay";
        overlay.style.cssText = [
            "position: fixed",
            "inset: 0",
            "z-index: 2147483647",
            "background: #121216",
            "color: #e8e8f0",
            "display: flex",
            "flex-direction: column",
            "align-items: center",
            "justify-content: center",
            "gap: 12px",
            "font-family: system-ui, -apple-system, sans-serif",
            "text-align: center",
            "padding: 24px"
        ].join(";");

        const svgNS = "http://www.w3.org/2000/svg";
        const icon = document.createElementNS(svgNS, "svg");
        icon.setAttribute("width", "48");
        icon.setAttribute("height", "48");
        icon.setAttribute("viewBox", "0 0 24 24");
        icon.setAttribute("fill", "none");
        icon.setAttribute("stroke", "#ef5350");
        icon.setAttribute("stroke-width", "2");
        icon.setAttribute("stroke-linecap", "round");
        icon.setAttribute("stroke-linejoin", "round");

        const pathLine = document.createElementNS(svgNS, "path");
        pathLine.setAttribute("d", "M12 2v10");
        const pathArc = document.createElementNS(svgNS, "path");
        pathArc.setAttribute("d", "M18.4 6.6a9 9 0 1 1-12.77.04");
        icon.appendChild(pathLine);
        icon.appendChild(pathArc);

        const heading = document.createElement("h2");
        heading.style.cssText = "margin: 8px 0 0; font-size: 1.5rem; font-weight: 600;";
        heading.textContent = title || "DiffusionDeck";

        const desc = document.createElement("p");
        desc.style.cssText = "margin: 0; font-size: 0.95rem; color: #a0a0b2; max-width: 480px;";
        desc.textContent = message || "";

        overlay.appendChild(icon);
        overlay.appendChild(heading);
        overlay.appendChild(desc);
        document.body.appendChild(overlay);
        document.title = title || "DiffusionDeck";

        setTimeout(() => {
            try {
                if (window.Blazor && typeof window.Blazor.disconnect === "function") {
                    window.Blazor.disconnect();
                }
            } catch {
            }
            try {
                window.close();
            } catch {
            }
        }, 100);
    }
};
