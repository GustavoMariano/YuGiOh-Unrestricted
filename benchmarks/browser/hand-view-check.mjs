import { viewport } from "./frontend-check.mjs";

const enemy = ".opponent-hand-cards";
const own = ".player-bottom .hand-cards";
const card = enemy + " .card-btn:nth-child(2)";
const click = (ui, selector) => ui.ev("document.querySelector(" + JSON.stringify(selector) + ").click()");
const backs = (ui, count) => ui.until("document.querySelectorAll('" + enemy + " img[alt=\"Hidden card\"]').length===" + count, count + " hidden cards");

export async function handView(a,b,login,prepare) {
    for (const [ui,name] of [[a,"HandRequester"],[b,"HandOwner"]]) {
        await login(ui,name,"Synthetic "+crypto.randomUUID(),true);
        await prepare(ui);
    }
    await a.go("/lobby","Create Battle"); await a.click("Create Battle"); await a.includes("Deck 1 (3)");
    const code = await a.ev("location.pathname.split('/').pop()");
    await b.go("/lobby","Join Battle");
    await b.until("document.readyState==='complete'", "Join form ready");
    await b.ev("(()=>{const f=document.querySelector('form[action=\"/lobby/join\"]'); f.elements.code.value=" +
        JSON.stringify(code) + ";f.requestSubmit();})()");
    await b.includes("Deck 1 (3)");
    await a.click("Deck 1 (3)"); await a.click("Ready"); await a.includes("You: Ready");
    await b.click("Deck 1 (3)"); await b.click("Ready");
    await a.includes("Your Hand"); await b.includes("Your Hand");
    await a.click("Draw 1");
    await b.click("Draw cards");
    await backs(a,2);
    await b.click("Draw 1"); await backs(a,3);

    const key = await a.ev("document.querySelector("+JSON.stringify(card)+").dataset.duelCard");
    await click(a,card); await a.click("View this card");
    await b.click("Decline"); await a.includes("Declined"); await backs(a,3);
    await a.click("View this card"); await b.click("Approve");
    await backs(a,2);
    await a.until("document.querySelector('#battle-inspector .duel-card-detail')?.innerText.includes('Synthetic large fixture')", "Selected card details shown in place");
    const revealed = await a.ev("Array.from(document.querySelectorAll('" + enemy + " .card-btn')).filter(e=>e.querySelector('img').alt!=='Hidden card').map(e=>e.dataset.duelCard)");
    if (revealed.length!==1 || revealed[0]!==key) throw Error("The view changed the wrong card");
    if (await b.ev("Boolean(document.querySelector('.shared-card-view li'))")) throw Error("Owner received requester-only view details");
    await b.click("End view"); await backs(a,3);
    await a.until("!document.querySelector('#battle-inspector .duel-card-detail')", "Details hidden when view ends");

    for (const [size, width, opposite] of [[[1366,768],86.016,28],[[390,844,true],81.024,24],[[844,390,true],60.84,24]]) {
        await viewport(a,size);
        await a.until("(()=>{const own=document.querySelector('" + own + " img').getBoundingClientRect(); " +
            "const opposing=document.querySelector('" + enemy + " img').getBoundingClientRect();return " +
            "Math.abs(own.width-"+width+")<1&&Math.abs(opposing.width-"+opposite+")<1&&" +
            "Math.abs(own.height/own.width-1.4)<.02&&document.documentElement.scrollWidth===document.documentElement.clientWidth;})()",
            "Hand dimensions and page fit at "+size.slice(0,2).join("x"));
    }
}
