const bindings = new WeakMap();
const menuAnchor = new WeakMap();
const mouseDesktop = matchMedia("(hover: hover) and (pointer: fine)");

export function attach(root, callbacks) {
    const controller = new AbortController();
    const { signal } = controller;
    let dragging, over, holding, lastPress, suppressClick, menuOrigin;
    const cardAt = target => target instanceof Element ? target.closest("[data-duel-card]") : null;
    const targetAt = target => target instanceof Element ? target.closest("[data-duel-target]") : null;
    const menu = () => root.querySelector("[data-duel-menu]");
    const invoke = (action, card = null, destination = null, x = 0, y = 0) =>
        callbacks.invokeMethodAsync("CardGesture", action, card, destination, x, y).catch(() => {});
    const stopHold = () => {
        if (holding) clearTimeout(holding.timer);
        holding = undefined;
    };
    const clearDrag = () => {
        root.classList.remove("duel-dragging");
        for (const target of root.querySelectorAll(".duel-drag-target")) target.classList.remove("duel-drag-target");
        over?.classList.remove("duel-over");
        dragging?.element.classList.remove("duel-drag-source");
        dragging = over = undefined;
    };
    const close = (restoreFocus = false) => {
        if (!menu()) return;
        invoke("close");
        if (restoreFocus) (menuAnchor.get(root) ?? menuOrigin)?.focus({ preventScroll: true });
        menuAnchor.delete(root);
    };
    const open = (card, x, y) => {
        menuOrigin = card;
        menuAnchor.delete(root);
        invoke("menu", card.dataset.duelCard, null, x, y);
    };

    root.addEventListener("pointerdown", event => {
        stopHold();
        suppressClick = undefined;
        const card = cardAt(event.target);
        lastPress = { card, pointer: event.pointerType };
        if (!card || root.dataset.duelBlocked === "true") return;
        card.draggable = Boolean(card.dataset.duelMoves) && mouseDesktop.matches && event.pointerType === "mouse";
        if (event.pointerType !== "touch" && event.pointerType !== "pen") return;
        const point = { id: event.pointerId, x: event.clientX, y: event.clientY };
        holding = { ...point, timer: setTimeout(() => {
            holding = undefined;
            if (!card.isConnected || root.dataset.duelBlocked === "true") return;
            suppressClick = card;
            open(card, point.x, point.y);
        }, 500) };
    }, { signal });

    root.addEventListener("pointermove", event => {
        if (holding?.id === event.pointerId && Math.hypot(event.clientX - holding.x, event.clientY - holding.y) > 10) stopHold();
    }, { signal, passive: true });
    for (const name of ["pointerup", "pointercancel", "pointerleave"])
        root.addEventListener(name, stopHold, { signal });

    root.addEventListener("contextmenu", event => {
        const card = cardAt(event.target);
        if (!card) return;
        event.preventDefault();
        if (!mouseDesktop.matches || suppressClick === card || root.dataset.duelBlocked === "true") return;
        const rect = card.getBoundingClientRect();
        open(card, event.clientX || rect.left + rect.width / 2, event.clientY || rect.top + rect.height / 2);
    }, { signal });

    document.addEventListener("click", event => {
        if (suppressClick && cardAt(event.target) === suppressClick) {
            event.preventDefault();
            event.stopImmediatePropagation();
            suppressClick = undefined;
        } else if (menu() && !menu().contains(event.target)) {
            event.preventDefault();
            event.stopImmediatePropagation();
            close();
        }
    }, { signal, capture: true });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && menu()) {
            event.preventDefault();
            event.stopPropagation();
            close(true);
        }
    }, { signal, capture: true });
    document.addEventListener("scroll", event => {
        stopHold();
        if (menu() && !menu().contains(event.target)) close();
    }, { signal, capture: true, passive: true });
    window.addEventListener("resize", () => close(), { signal });

    root.addEventListener("pointerover", event => {
        const card = cardAt(event.target);
        if (mouseDesktop.matches && event.pointerType === "mouse" && card && !card.contains(event.relatedTarget) && !dragging && !menu())
            invoke("hover", card.dataset.duelCard);
    }, { signal });
    root.addEventListener("pointerout", event => {
        const card = cardAt(event.target);
        if (mouseDesktop.matches && event.pointerType === "mouse" && card && !card.contains(event.relatedTarget) && !dragging)
            invoke("leave");
    }, { signal });

    root.addEventListener("dragstart", event => {
        const card = cardAt(event.target);
        if (!card?.dataset.duelMoves || !mouseDesktop.matches || lastPress?.card !== card || lastPress.pointer !== "mouse" ||
            root.dataset.duelBlocked === "true" || menu()) {
            event.preventDefault();
            return;
        }
        dragging = { element: card, key: card.dataset.duelCard, destinations: new Set(card.dataset.duelMoves.split(" ")) };
        for (const target of root.querySelectorAll("[data-duel-target]")) {
            if (accepts(target)) target.classList.add("duel-drag-target");
        }
        // The browser's drag image is the card as rendered in this player's projection.
        event.dataTransfer.setData("text/plain", "Unrestricted");
        event.dataTransfer.effectAllowed = "move";
        root.classList.add("duel-dragging");
        card.classList.add("duel-drag-source");
    }, { signal });
    root.addEventListener("dragover", event => {
        if (!dragging) return;
        const candidate = targetAt(event.target);
        const valid = accepts(candidate) && root.dataset.duelBlocked !== "true" ? candidate : null;
        if (over !== valid) {
            over?.classList.remove("duel-over");
            over = valid;
            over?.classList.add("duel-over");
        }
        if (!valid) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = "move";
    }, { signal });
    root.addEventListener("drop", event => {
        if (!dragging) return;
        event.preventDefault();
        const target = targetAt(event.target);
        if (accepts(target) && root.dataset.duelBlocked !== "true")
            invoke("drop", dragging.key, target.dataset.duelTarget);
        clearDrag();
    }, { signal });
    document.addEventListener("dragend", clearDrag, { signal });

    function accepts(target) {
        if (!target || target.dataset.duelUnavailable === "true") return false;
        const key = target.dataset.duelTarget;
        return dragging.destinations.has(key.slice(0, key.lastIndexOf(":")));
    }

    bindings.set(root, () => {
        controller.abort();
        stopHold();
        clearDrag();
    });
}

export function positionAtTarget(root, key) {
    const target = root.querySelector(`[data-duel-target="${key}"]`);
    const rect = target?.getBoundingClientRect();
    if (target) menuAnchor.set(root, target.querySelector("button"));
    position(root, rect?.left ?? innerWidth / 2, rect?.bottom ?? innerHeight / 2);
}

export function position(root, x, y) {
    const menu = root.querySelector("[data-duel-menu]");
    if (!menu) return;
    const padding = 8;
    const viewport = window.visualViewport;
    const left = viewport?.offsetLeft ?? 0;
    const top = viewport?.offsetTop ?? 0;
    const width = viewport?.width ?? innerWidth;
    const height = viewport?.height ?? innerHeight;
    menu.style.maxWidth = Math.max(0, width - 2 * padding) + "px";
    menu.style.maxHeight = Math.max(0, height - 2 * padding) + "px";
    const bounds = menu.getBoundingClientRect();
    menu.style.left = Math.max(left + padding, Math.min(x, left + width - bounds.width - padding)) + "px";
    menu.style.top = Math.max(top + padding, Math.min(y, top + height - bounds.height - padding)) + "px";
    menu.focus({ preventScroll: true });
}

export function detach(root) {
    bindings.get(root)?.();
    bindings.delete(root);
}
