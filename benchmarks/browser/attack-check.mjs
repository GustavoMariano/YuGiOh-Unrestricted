import { boardGeometry, language, tap, viewport } from "./frontend-check.mjs";
import { mouse } from "./duel-interactions-check.mjs";

const arrow = ".duel-attack-arrow";
const highlights = ".duel-attack-highlight";
const ownMonster = ".player-bottom .slot.monster .card-btn";
const enemyMonster = ".player-top .slot.monster img";
const targetSlot = slot => '.player-top [data-attack-slot$=":' + slot + '"] [data-attack-target]';
const click = (ui, label) => ui.until(
    "(()=>{const e=[...document.querySelectorAll('button:not(:disabled)')].find(b=>b.textContent.trim()===" +
    JSON.stringify(label) + ");if(!e)return false;e.click();return true;})()", label);
const clickIn = (ui, selector) => ui.until(
    "(()=>{const e=document.querySelector(" + JSON.stringify(selector) + ");if(!e||e.disabled)return false;e.click();return true;})()",
    selector);
const noOverflow = async ui => {
    const layout = await boardGeometry(ui);
    if (layout.width !== layout.scrollWidth || layout.bad || layout.overlaps.length)
        throw Error("Duel board overflows the viewport");
};

export async function attacks(a, b, login, deck, searchCatalog, count) {
    for (const [ui, name, card] of [[a, "FirstAttacker", "00009"], [b, "SecondAttacker", "00012"]]) {
        await login(ui, name, "Synthetic " + crypto.randomUUID(), true);
        await deck(ui, "Browser synthetic item " + card, "Synthetic large fixture");
        await searchCatalog(ui, "Browser synthetic item 00015");
        await ui.includes("Browser synthetic item 00015");
        await click(ui, "Add to Main Deck");
        await ui.until("document.querySelector('[data-deck-section=main]')?.innerText.includes('4 / 50 cards')", "Fourth card added");
        await click(ui, "Add to Main Deck");
        await ui.until("document.querySelector('[data-deck-section=main]')?.innerText.includes('5 / 50 cards')", "Fifth card added");
    }
    await a.go("/lobby", "Create Battle");
    await click(a, "Create Battle"); await a.includes("Deck 1 (5)");
    const code = await a.ev("location.pathname.split('/').pop()");
    await b.go("/lobby", "Join Battle");
    await b.until("document.readyState==='complete'", "Join form ready");
    await b.ev("(()=>{const form=document.querySelector('form[action=\"/lobby/join\"]');" +
        "form.elements.code.value=" + JSON.stringify(code) + ";form.requestSubmit();})()");
    await b.includes("Deck 1 (5)");
    await click(a, "Deck 1 (5)"); await click(a, "Ready"); await a.includes("You: Ready");
    await click(b, "Deck 1 (5)"); await click(b, "Ready");
    await a.includes("Your Hand"); await b.includes("Your Hand");
    await a.includes("Turn 1"); await b.includes("Turn 1");
    const [active, waiting] = await a.ev("[...document.querySelectorAll('button')].some(e=>e.textContent.trim()==='End turn')") ? [a, b] : [b, a];

    async function place(ui, position, slot) {
        const ownSlot = '.player-bottom [data-attack-slot$=":' + slot + '"]';
        await click(ui, "Draw 1");
        await clickIn(ui, ".player-bottom .hand-cards .card-btn");
        await clickIn(ui, ownSlot + " [data-duel-place]");
        await click(ui, position);
        await count(ui, ownSlot + " .card-btn", 1);
    }
    await place(active, "Summon", 0);
    await place(waiting, "Summon", 1);
    await clickIn(waiting, ownMonster);
    if (await waiting.ev("[...document.querySelectorAll('button')].some(e=>e.textContent.trim()==='Attack')"))
        throw Error("The waiting player can initiate an attack");
    await place(waiting, "Set in defense", 3);
    await count(active, enemyMonster + '[alt="Face-down card"]', 1);
    await clickIn(active, ownMonster);
    await click(active, "Attack");
    await count(active, "[data-attack-target]", 5);
    await click(active, "Cancel attack");
    await count(active, "[data-attack-target]", 0);
    await count(active, arrow, 0);
    await clickIn(active, ownMonster);
    await click(active, "Attack");
    const sent = Date.now();
    await mouse(active, targetSlot(3));
    for (const ui of [active, waiting]) {
        await count(ui, arrow, 1); await count(ui, highlights, 2);
        await ui.until("document.querySelector('.duel-log')?.innerText.includes('M4')", "Attack in public log");
        await noOverflow(ui);
    }
    await count(active, enemyMonster + '[alt="Face-down card"]', 1);
    await Promise.all([count(active, arrow, 0), count(waiting, arrow, 0)]);
    const elapsed = Date.now() - sent;
    if (elapsed < 4600 || elapsed > 6600) throw Error("Attack visual duration out of range: " + elapsed + " ms");
    await count(active, highlights, 0);
    await count(waiting, highlights, 0);

    await viewport(active, [390, 844, true]);
    await language(active, "pt-BR");
    await active.includes("Turno 1");
    await tap(active, ownMonster);
    await tap(active, ownMonster);
    await click(active, "Atacar");
    await tap(active, targetSlot(4));
    await count(active, arrow, 1);
    await count(waiting, arrow, 1);
    await active.until("document.querySelector('.duel-log')?.innerText.includes('ataque direto')", "Localized direct attack");
    await noOverflow(active);
    await count(active, enemyMonster + '[alt="Carta virada para baixo"]', 1);
    await Promise.all([count(active, arrow, 0), count(waiting, arrow, 0)]);

    for (const slot of [0, 2, 4]) await place(waiting, "Summon", slot);
    await count(active, enemyMonster, 5);
    await tap(active, ownMonster);
    await tap(active, ownMonster);
    await click(active, "Atacar");
    await count(active, "[data-attack-target]", 5);
    await tap(active, "#battle-attack");
    await count(active, arrow, 1);
    await count(waiting, arrow, 1);
}
