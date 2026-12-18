(() => {
    const following = new WeakMap();
    window.followDuelLog = (element) => {
        if (!following.has(element)) {
            following.set(element, true);
            element.addEventListener('scroll', () => {
                const atEnd = element.scrollHeight - element.clientHeight - element.scrollTop <= 8;
                following.set(element, atEnd);
            }, { passive: true });
        }
        if (following.get(element)) element.scrollTop = element.scrollHeight;
    };
})();
