(() => {
    let cardTrigger;
    document.addEventListener("change", event => {
        if (!event.target.matches("#catalog-type")) return;
        const numeric = event.target.value === "" || event.target.value === "Monster";
        for (const filter of event.target.form.querySelectorAll("[data-catalog-range]")) filter.disabled = !numeric;
    });
    document.addEventListener("click", (event) => {
        const trigger = event.target.closest("[data-card-detail]");
        if (trigger && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) {
            cardTrigger = { id: trigger.id, url: trigger.href };
        }
    }, true);
    document.addEventListener("invalid", ({ target }) => {
        if (!target.dataset.errorRequired) return;
        const error = target.validity.valueMissing ? target.dataset.errorRequired
            : target.validity.tooShort ? target.dataset.errorShort : "";
        target.setCustomValidity(error ?? "");
    }, true);
    document.addEventListener("input", ({ target }) => {
        if (target.dataset.errorRequired) target.setCustomValidity("");
    });
    document.addEventListener("submit", ({ target }) => {
        if (!target.dataset.deckScroll) return;
        try {
            const pane = document.querySelector(".deck-composition");
            const list = document.querySelector(".composition-list");
            sessionStorage.setItem("deck-editor-scroll", JSON.stringify({
                url: target.dataset.deckScroll, page: window.scrollY,
                pane: pane?.scrollTop ?? 0, list: list?.scrollTop ?? 0
            }));
        } catch { /* Storage may be disabled. The edit still goes through. */ }
    });

    window.unrestricted = {
        restoreDeckScroll() {
            try {
                const saved = JSON.parse(sessionStorage.getItem("deck-editor-scroll"));
                sessionStorage.removeItem("deck-editor-scroll");
                if (saved?.url !== location.pathname + location.search) return;
                requestAnimationFrame(() => {
                    const pane = document.querySelector(".deck-composition");
                    const list = document.querySelector(".composition-list");
                    if (pane) pane.scrollTop = saved.pane ?? 0;
                    if (list) list.scrollTop = saved.list;
                    window.scrollTo(0, saved.page);
                });
            } catch { /* Scroll restoration is optional. */ }
        },
        language(cookie, language) {
            const secure = location.protocol === "https:" ? "; Secure" : "";
            document.cookie = cookie + "=" + language + "; Path=/; Max-Age=31536000; SameSite=Lax" + secure;
            document.documentElement.lang = language;
            document.querySelectorAll("[data-error-required]").forEach(input => input.setCustomValidity(""));
        },
        showDetails(dialog, catalogTrigger, deckTrigger) {
            if (!dialog || dialog.open || !dialog.isConnected) return;
            if (cardTrigger?.url !== location.href) {
                const trigger = document.getElementById(catalogTrigger) ?? document.getElementById(deckTrigger);
                cardTrigger = { id: trigger?.id, url: location.href };
            }
            dialog.addEventListener("cancel", (event) => {
                event.preventDefault();
                dialog.querySelector("[data-close-detail]")?.click();
            });
            const close = dialog.querySelector("[data-close-detail]");
            const contents = dialog.querySelector(".dialog-body");
            dialog.addEventListener("click", (event) => {
                if (event.target !== dialog) return;
                const bounds = dialog.getBoundingClientRect();
                if (event.clientX < bounds.left || event.clientX > bounds.right ||
                    event.clientY < bounds.top || event.clientY > bounds.bottom) close.click();
            });
            dialog.addEventListener("keydown", (event) => {
                if (event.key !== "Tab") return;
                const last = event.shiftKey ? close : contents;
                if (document.activeElement === last) {
                    event.preventDefault();
                    (event.shiftKey ? contents : close).focus();
                }
            });
            dialog.showModal();
        },
        restoreDetailsFocus() {
            const target = document.getElementById(cardTrigger?.id) ?? document.getElementById("catalog-title");
            cardTrigger = undefined;
            target?.focus();
        },
        focusBattle(target) {
            const element = document.getElementById("battle-" + target);
            if (target === "attack") {
                (document.querySelector("[data-attack-target]:enabled") ?? element ??
                    document.getElementById("battle-cancel-attack"))?.focus();
                return;
            }
            const control = target === "slot"
                ? document.querySelector(".player-bottom [data-duel-place]:enabled") ?? document.querySelector(".board [data-duel-place]:enabled")
                : element?.querySelector(".rail-close") ?? element;
            if (control?.getClientRects().length) control.focus();
            if (target === "activity") {
                const log = element?.querySelector(".duel-log");
                if (log) window.followDuelLog(log);
            }
        }
    };
})();
