import { boardGeometry, language, tap, viewport } from "./frontend-check.mjs";

const main = '[data-deck-section="main"]';
const extra = '[data-deck-section="extra"]';
const own = ".player-bottom .extra-deck-zone button";
const opponent = ".player-top .extra-deck-zone button";
const list = ".zone-list [data-duel-card]";
const match = selector => "document.querySelector(" + JSON.stringify(selector) + ")";
const textIn = (ui, selector, value) => ui.until(
    match(selector) + "?.innerText.includes(" + JSON.stringify(value) + ")", value + " in " + selector);
const click = async (ui, selector) => {
    await ui.until(match(selector) + " && !" + match(selector) + ".disabled", selector);
    await ui.ev(match(selector) + ".click()");
};
const cards = (ui, count) => ui.until(
    "document.querySelectorAll(" + JSON.stringify(list) + ").length===" + count, count + " listed cards");

export async function extraDeck(a, b, login, deck, searchCatalog) {
    const mainCard = "Browser synthetic item 00009";
    const ownCard = "Browser synthetic item 00002";
    const opponentCard = "Browser synthetic item 00005";
    for (const [ui, name, extraCard] of [[a, "ExtraRequester", ownCard], [b, "ExtraOwner", opponentCard]]) {
        await login(ui, name, "Synthetic " + crypto.randomUUID(), true);
        await deck(ui, mainCard, "Synthetic large fixture");
        await searchCatalog(ui, extraCard);
        await ui.includes("Add to Extra Deck");
        await ui.click("Add to Extra Deck");
        await textIn(ui, extra, "1 / 15 cards");
        await textIn(ui, extra, extraCard);
        await textIn(ui, main, mainCard);
        await textIn(ui, main, "3 / 50 cards");
        if (ui === a) {
            await click(a, extra + ' button[type="submit"][name="section"]');
            await textIn(a, extra, "2 / 15 cards");
            await click(a, extra + ' form[action*="/remove"] button');
            await textIn(a, extra, "1 / 15 cards");
            await viewport(a, [1366, 900]);
            await a.ev("scrollTo(0,0)");
            await a.shot("editor-extra-deck");
            await viewport(a, [390, 844, true]);
            await language(a, "pt-BR");
            await textIn(a, main, "Deck Principal");
            await textIn(a, extra, "Deck Extra");
            await a.until("document.documentElement.scrollWidth===document.documentElement.clientWidth",
                "Mobile deck editor fits its viewport");
            await language(a, "en");
            await viewport(a, [1366, 768]);
        }
    }

    await a.go("/lobby", "Create Battle");
    await a.click("Create Battle");
    await a.includes("Deck 1 (3)");
    const path = await a.ev("location.pathname");
    await b.go("/lobby", "Join Battle");
    await b.until("document.readyState==='complete'", "Join form ready");
    await b.ev("(()=>{const form=document.querySelector('form[action=\"/lobby/join\"]');" +
        "form.elements.code.value=" + JSON.stringify(path.split("/").pop()) + ";form.requestSubmit();})()");
    await b.includes("Deck 1 (3)");
    await a.click("Deck 1 (3)"); await a.click("Ready"); await a.includes("You: Ready");
    await b.click("Deck 1 (3)"); await b.click("Ready");
    await a.includes("Your Hand"); await b.includes("Your Hand");
    await textIn(a, own, "Extra Deck (1)");
    await textIn(a, opponent, "Extra Deck (1)");
    await click(a, own);
    await textIn(a, list, ownCard);
    await a.click("Close zone");
    await click(a, opponent);
    await cards(a, 0);
    await a.click("View Extra Deck");
    await b.click("Decline"); await a.includes("Declined"); await cards(a, 0);
    await a.click("View Extra Deck"); await b.click("Approve");
    await textIn(a, list, opponentCard);
    await cards(a, 1);
    await click(a, list);
    await textIn(a, "#battle-inspector .duel-card-detail", opponentCard);
    await a.shot("campo-extra-deck");
    await a.click("Move to my hand"); await b.click("Approve");
    await textIn(a, opponent, "Extra Deck (0)");
    await a.until("document.querySelector('.player-bottom .hand-cards img')?.alt===" +
        JSON.stringify(opponentCard), "Card moved to requester hand");

    await viewport(a, [390, 844, true]);
    await language(a, "pt-BR");
    await textIn(a, own, "Deck Extra (1)");
    await tap(a, own);
    await textIn(a, list, ownCard);
    const geometry = await boardGeometry(a);
    if (geometry.width !== geometry.scrollWidth || geometry.bad || geometry.overlaps.length)
        throw Error("The mobile duel board overflows its viewport");
    await a.go(path, "Deck Extra (1)");
    await textIn(a, opponent, "Deck Extra (0)");
    await tap(a, own);
    await textIn(a, list, ownCard);
}
