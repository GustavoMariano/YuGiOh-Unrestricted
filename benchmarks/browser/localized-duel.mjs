import { language } from "./frontend-check.mjs";

const log = ".duel-log";
const number = ui => ui.ev("Number(document.querySelector('.duel-log').dataset.lastEvent)");
const sequence = ui => ui.ev("Array.from(document.querySelectorAll('.duel-log li'),e=>Number(e.dataset.event))");

const match = (ui, selector, text) => ui.until(
    "document.querySelector(" + JSON.stringify(selector) + ")?.textContent.includes(" + JSON.stringify(text) + ")",
    selector + " · " + text);
async function click(ui, selector) {
    const element = "document.querySelector(" + JSON.stringify(selector) + ")";
    await ui.until(element + " && !" + element + ".matches(':disabled')", selector);
    await ui.ev(element + ".click()");
}
const expectNumber = (ui, value) => ui.until("Number(document.querySelector('.duel-log').dataset.lastEvent)===" + value, "Log through " + value);

async function comparePages(first, second) {
    const expected = await sequence(first);
    const actual = await sequence(second);
    if (expected.length !== 50 || expected.some((value, index) => actual[index] !== value ||
        (index > 0 && value !== expected[index - 1] + 1)) || actual.length !== expected.length)
        throw Error("Log window or sequence differs between languages");
    return expected;
}

export async function changeLife(ui, player, delta) {
    const selector = ".player-" + player + " .life-control";
    await ui.ev("(() => {const input=document.querySelector(" + JSON.stringify(selector+" input") +
        ");input.value=" + JSON.stringify(String(Math.abs(delta))) + ";input.dispatchEvent(new Event('input',{bubbles:true}));})()");
    await click(ui, selector + (delta > 0 ? " [data-life-add]" : " [data-life-subtract]"));
}

export async function localizedDuel(first, second, reconnect, functionalOnly = false) {
    await first.go("/lobby", "Create Battle");
    await first.click("Create Battle");
    await first.includes("Deck 1 (3)");
    const battle = await first.ev("location.pathname");
    await second.go("/lobby", "Join Battle");
    await second.enter("[name=code]", battle.split("/").pop());
    await second.click("Join Battle");
    await second.includes("Synthetic renamed deck (3)");
    await first.click("Deck 1 (3)");
    await first.click("Ready");
    await first.includes("You: Ready");
    await second.click("Synthetic renamed deck (3)");
    await second.click("Ready");
    await first.includes("Your Hand");
    await second.includes("Your Hand");

    await first.click("Shuffle");
    await match(first, log, "shuffle DuelOperator's deck");
    await first.click("Draw 1");
    await match(first, log, "draw one card from DuelOperator's deck");
    await second.click("Draw 1");
    await first.includes("Inspect hand (1)");
    await click(first, ".player-bottom .hand-cards .card-btn");
    await click(first, ".player-bottom .monster [data-duel-place]");
    await first.click("Set in defense");
    await match(first, log, "(face down)");
    await click(first, ".player-bottom .monster .card-btn");
    await first.click("Switch position");
    await match(first, log, "change a card's position");
    await changeLife(first, "bottom", -1000);
    await match(first, log, "8000 to 7000");
    await first.click("Coin");
    await match(first, log, "Coin:");
    await second.click("Dice");
    await match(second, log, "Dice:");

    await first.click("Inspect hand (1)");
    await first.click("View all");
    await match(second, ".action-required p", "requested to view 1 card in DuelGuest's hand");
    const pendingThrough = await number(second);
    const pendingSequence = await sequence(second);
    await language(second, "pt-BR");
    await match(second, ".action-required p", "pediu autorização para ver 1 carta na mão de DuelGuest");
    if (await number(second) !== pendingThrough ||
        JSON.stringify(await sequence(second)) !== JSON.stringify(pendingSequence))
        throw Error("Language change modified existing event numbers");
    for (const text of [
        "embaralhar o deck de DuelOperator", "comprar uma carta do deck de DuelOperator",
        "da mão de DuelOperator para o campo de monstros de DuelOperator (virada para baixo)",
        "mudar a posição de uma carta no campo de monstros de DuelOperator",
        "8000 para 7000", "Moeda:", "Dado:"
    ]) await match(second, log, text);
    if (functionalOnly) {
        await changeLife(first, "top", 200);
        await match(second, log, "Alterou os pontos de vida de DuelGuest de 8000 para 8200.");
        await changeLife(second, "top", -100);
        await match(first, log, "Changed DuelOperator's life points from 7000 to 6900.");
        await first.shot("vida-en");
        await second.shot("vida-pt");
    }

    await first.shot("pending-en");
    await second.shot("pending-pt");
    await second.click("Recusar");
    await match(first, log, "Declined a permission request.");
    await match(second, log, "Recusou uma solicitação");
    await first.click("View all");
    await first.click("Cancel request");
    await match(second, log, "Cancelou uma solicitação");
    await first.click("View all");
    await match(second, ".action-required p", "1 carta");
    await second.click("Autorizar");
    await first.until("document.querySelectorAll('.shared-card-view li').length===1", "Authorized card visible to requester");
    await match(second, ".shared-card-view p", "pode ver 1 carta na mão");
    if (await second.ev("document.querySelectorAll('.shared-card-view li').length") !== 0 ||
        await second.ev("document.querySelector('.duel-log').textContent.includes('Synthetic Test Card')"))
        throw Error("Private card identity appeared in the public display");
    await match(second, log, "Abriu uma visualização compartilhada de 1 carta na mão.");
    await match(second, log, "Autorizou e concluiu uma solicitação.");
    await first.shot("shared-en");
    await second.shot("shared-pt");
    await second.click("Encerrar visualização");
    await match(second, log, "Encerrou uma visualização compartilhada.");
    await first.until("!document.querySelector('.shared-card-view')", "Temporary view closed");

    await click(second, ".consent input");
    await match(second, log, "Ativou o consentimento geral");
    await first.click("View all");
    await first.until("document.querySelectorAll('.shared-card-view li').length===1", "Consent allowed temporary view");
    await second.click("Encerrar visualização");
    await first.until("!document.querySelector('.shared-card-view')", "View allowed by consent closed");
    await click(second, ".consent input");
    await match(second, log, "Desativou o consentimento geral");
    await first.click("View all");
    await match(second, ".action-required p", "pediu autorização");
    await first.click("Cancel request");
    await second.until("!document.querySelector('.action-required')", "No requests need action");

    const previous = await number(first);
    const rolls = functionalOnly ? Math.max(1, 53 - previous) : 55;
    for (let i = 1; i <= rolls; i++) {
        await first.click("Coin");
        await expectNumber(first, previous + i);
    }
    const before = await number(first);
    await expectNumber(second, before);
    const latest = await comparePages(first, second);
    await second.click("Eventos anteriores");
    await match(second, log, "8000 para 7000");
    const older = await sequence(second);
    await language(second, "en");
    await match(second, log, "8000 to 7000");
    if (JSON.stringify(older) !== JSON.stringify(await sequence(second)))
        throw Error("Language change reset the history page");
    await language(second, "pt-BR");
    await second.click("Últimos eventos");
    await comparePages(first, second);

    const reconnectMs = await reconnect();
    await expectNumber(second, before);
    const restored = await comparePages(first, second);
    if (JSON.stringify(latest) !== JSON.stringify(restored)) throw Error("Reconnect changed event sequence");
    await match(second, log, "Moeda:");
    await first.shot("history-en");
    await second.shot("history-pt");

    await first.click("End duel");
    await first.click("Confirm end duel");
    await match(second, log, "Encerrou o duelo.");
    await match(first, log, "Ended the duel.");
    await comparePages(first, second);
    await first.shot("finished-en");
    await second.shot("finished-pt");
    return { eventsBeforeEnd: before, renderedEvents: latest.length, firstVisibleEvent: latest[0], reconnectMs };
}
