const overlays = new WeakMap();

export function clear(overlay) {
    if (!overlay) return;
    const state = overlays.get(overlay);
    if (state) {
        clearTimeout(state.timer);
        state.resize.disconnect();
        overlays.delete(overlay);
    }
    overlay.replaceChildren();
}

export function render(overlay, attacks) {
    if (!overlay?.isConnected) return;
    clear(overlay);
    if (!attacks.length) return;

    const board = overlay.parentElement;
    const started = performance.now();
    let active = attacks.map(attack => ({ ...attack, end: started + attack.remaining }));
    const state = { resize: new ResizeObserver(repaint), timer: null };
    overlays.set(overlay, state);
    state.resize.observe(board);
    repaint();

    function repaint() {
        if (!overlay.isConnected) { clear(overlay); return; }
        clearTimeout(state.timer);
        const now = performance.now();
        active = active.filter(attack => attack.end > now);
        if (!active.length) { clear(overlay); return; }

        const origin = overlay.getBoundingClientRect();
        const marks = document.createDocumentFragment();
        for (const attack of active) {
            const source = board.querySelector(`[data-attack-slot="${attack.attackerSeat}:${attack.attackerSlot}"]`);
            const target = attack.targetSlot === null
                ? board.querySelector(`[data-duel-player="${attack.targetSeat}"]`)
                : board.querySelector(`[data-attack-slot="${attack.targetSeat}:${attack.targetSlot}"]`);
            if (!source || !target) continue;
            const from = mark(source);
            const to = mark(target);
            const dx = to.x - from.x;
            const dy = to.y - from.y;
            const arrow = document.createElement("span");
            arrow.className = "duel-attack-arrow";
            arrow.style.left = from.x + "px";
            arrow.style.top = from.y + "px";
            arrow.style.width = Math.hypot(dx, dy) + "px";
            arrow.style.transform = `rotate(${Math.atan2(dy, dx)}rad)`;
            marks.append(arrow);
        }
        overlay.replaceChildren(marks);
        state.timer = setTimeout(repaint, Math.min(...active.map(attack => attack.end)) - now);

        function mark(element) {
            const rect = element.getBoundingClientRect();
            const x = rect.left - origin.left;
            const y = rect.top - origin.top;
            const highlight = document.createElement("span");
            highlight.className = "duel-attack-highlight";
            Object.assign(highlight.style, { left: x + "px", top: y + "px", width: rect.width + "px", height: rect.height + "px" });
            marks.append(highlight);
            return { x: x + rect.width / 2, y: y + rect.height / 2 };
        }
    }
}
