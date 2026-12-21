import { DatabaseSync } from "node:sqlite";
import { boardGeometry, language, tap, viewport } from "./frontend-check.mjs";
import { drag, hold, mouse, point } from "./duel-interactions-check.mjs";

const form = ".random-deck";
const hand = ".player-bottom .hand-cards .card-btn";
const own = ".player-bottom .banished-zone";
const other = ".player-top .banished-zone";
const zoneCard = ".zone-list [data-duel-card]";
const menu = "[data-duel-menu]";
const query = selector => "document.querySelector(" + JSON.stringify(selector) + ")";
const count = (ui, selector, n) => ui.until(
    "document.querySelectorAll(" + JSON.stringify(selector) + ").length===" + n, selector + " (" + n + ")");
const contains = (ui, selector, value) => ui.until(
    query(selector) + "?.innerText.includes(" + JSON.stringify(value) + ")", value);

async function fill(ui, name, amounts, total) {
    const fields = ["LowLevelMonsters", "HighLevelMonsters", "Spells", "Traps"];
    for (let attempt = 0; attempt < 20; attempt++) {
        for (const [index, field] of fields.entries()) {
            await ui.enter("#" + field, String(amounts[index]));
            await ui.ev(query("#" + field) + ".dispatchEvent(new Event('input',{bubbles:true}))");
        }
        await new Promise(resolve => setTimeout(resolve,150));
        if ((await ui.ev(query(form + " output") + ".textContent")).includes(total + " / 50")) {
            await ui.enter("#random-deck-name", name);
            return;
        }
    }
    throw Error("Generator total expected " + total + " but displayed " + await ui.ev(query(form + " output") + ".textContent"));
}

export async function randomDeckAndBanished(a, b, dbPath, login) {
    const db = new DatabaseSync(dbPath);
    try {
        db.exec("UPDATE Cards SET Level=4, Attack=1500, Defense=1200 WHERE CardId BETWEEN 500001 AND 500063 AND Type=0");
        db.exec("UPDATE Cards SET Level=5 WHERE CardId BETWEEN 500064 AND 500084 AND Type=0");
    } finally { db.close(); }

    await login(a, "BanishedAlpha", "Synthetic " + crypto.randomUUID(), true);
    await login(b, "BanishedBeta", "Synthetic " + crypto.randomUUID(), true);
    await viewport(a, [1920,1080]);
    await a.go("/decks", "Generate a random deck");
    await a.click("Generate a random deck");
    await fill(a, "Conjunto demonstrativo", [22,5,9,6],42);
    await language(a,"pt-BR");
    await fill(a, "Conjunto demonstrativo", [22,5,9,6],42);
    await a.click("Gerar deck");
    await contains(a, "[role=alert]", "quantidade solicitada 22, cartas distintas disponíveis 21");
    await a.shot("disponibilidade-insuficiente");
    await a.go("/decks/random", "Gerar deck aleatório");
    await fill(a, "Conjunto demonstrativo", [20,5,9,6],40);
    await a.shot("gerador-preenchido");
    await a.click("Gerar deck");
    await a.until("location.pathname.startsWith('/deckbuilder/')", "Generated deck opened in editor");
    await a.includes("Conjunto demonstrativo");
    await a.includes("40 / 50");
    await a.shot("deck-gerado");
    await language(a,"en");

    await viewport(b,[390,844,true]);
    await b.go("/decks/random","Generate a random deck");
    await fill(b,"Zero-category deck",[0,0,4,0],4);
    for (const size of [[1366,768],[1920,1080],[2560,1440],[768,1024],[1024,768],
        [360,800,true],[390,844,true],[844,390,true]]) {
        await viewport(b,size);
        await b.until("document.documentElement.scrollWidth===document.documentElement.clientWidth",
            "Generator fits " + size.slice(0,2).join("x"));
    }
    await b.click("Generate deck");
    await b.until("location.pathname.startsWith('/deckbuilder/')", "Second generated deck opened");
    await b.includes("4 / 50");

    await a.go("/lobby","Create Battle");
    await a.click("Create Battle");
    await a.includes("Conjunto demonstrativo (40)");
    const battle = await a.ev("location.pathname");
    await b.go("/lobby","Join Battle");
    await b.until("document.readyState==='complete' && Boolean(document.querySelector('form[action=\"/lobby/join\"]'))", "Join form ready");
    await b.ev("(()=>{const f=document.querySelector('form[action=\"/lobby/join\"]'); f.elements.code.value=" +
        JSON.stringify(battle.split("/").pop()) + "; f.requestSubmit();})()");
    await b.includes("Zero-category deck (4)");
    await a.click("Conjunto demonstrativo (40)"); await a.click("Ready"); await a.includes("You: Ready");
    await b.click("Zero-category deck (4)"); await b.click("Ready");
    await a.includes("Your Hand"); await b.includes("Your Hand");
    await viewport(b,[1366,768]);
    const grave = ".player-bottom .graveyard";
    const field = ".player-bottom .field-magic";
    const monster = ".player-bottom .monster:nth-child(2)";
    const spell = ".player-bottom .spelltrap:nth-child(2)";
    const placement = "[data-placement-menu]";
    const logNumber = ui => ui.ev("Number(document.querySelector('.duel-log').dataset.lastEvent)");
    const fits = "(()=>{const m=document.querySelector('[data-placement-menu]');if(!m)return false;const r=m.getBoundingClientRect();return r.left>=0&&r.top>=0&&r.right<=innerWidth&&r.bottom<=innerHeight;})()";
    await a.click("Draw 1"); await count(a,hand,1);
    await language(a,"pt-BR");
    const before = await logNumber(a);
    await drag(a,hand,own + " button");
    await contains(a,own,"Banidas (0)");
    if (await logNumber(a) !== before) throw Error("Direct banishment changed the log");
    await drag(a,hand,monster);
    await a.until(fits,"Monster placement menu fits");
    await contains(a,placement,"Invocar");
    await contains(a,placement,"Posicionar");
    await a.shot("menu-monstros");
    await a.click("Cancelar");
    await count(a,placement,0); await count(a,monster + " img",0); await count(a,hand,1);
    if (await logNumber(a) !== before) throw Error("Cancel moved a card");
    await mouse(a,monster + " [data-duel-place]");
    await a.click("Posicionar");
    await count(a,monster + " img.defense",1);
    const secondMonster = ".player-bottom .monster:nth-child(3)";
    await drag(a,monster + " .card-btn",secondMonster);
    await count(a,secondMonster + " img.defense",1);
    await count(a,placement,0);
    await drag(a,secondMonster + " .card-btn",spell);
    await a.until(fits,"Spell/trap placement menu fits");
    await contains(a,placement,"Ativar");
    await contains(a,placement,"Preparar");
    await a.shot("menu-magias-armadilhas");
    await a.click("Preparar");
    await count(a,spell + " img:not(.defense)[src$='card-back.jpg']",1);

    await b.click("Draw 1"); await count(b,hand,1);
    await viewport(b,[390,844,true]);
    await tap(b,hand);
    await tap(b,monster + " [data-duel-place]");
    await b.until(fits,"Touch placement menu fits");
    await tap(b,placement + " button:first-child");
    await count(b,monster + " img:not(.defense)",1);
    await viewport(b,[1366,768]);

    await mouse(a,spell + " .card-btn");
    await mouse(a,field + " [data-duel-place]");
    await count(a,field + " img:not(.defense)",1);
    await count(a,placement,0);
    await mouse(a,field + " .card-btn","right");
    await contains(a,menu,"Retornar ao topo do meu deck");
    await a.shot("zona-de-campo");
    await a.click("Enviar ao cemitério");
    await contains(a,grave,"Cem. (1)");
    await mouse(a,grave + " button"); await count(a,zoneCard,1);
    await mouse(a,zoneCard,"right");
    for (const action of ["Pegar para minha mão","Colocar no meu campo","Retornar ao topo do meu deck","Banir carta"])
        await contains(a,menu,action);
    await a.shot("cemiterio");
    await a.click("Fechar"); await count(a,menu,0);
    await drag(a,zoneCard,own + " button");
    await contains(a,own,"Banidas (1)");
    await contains(b,other,"Banished (1)");
    await a.click("Fechar zona");
    await mouse(a,own + " button"); await count(a,zoneCard,1);
    const cardName = await a.ev(query(zoneCard) + ".innerText.trim()");
    await a.api("Input.dispatchMouseEvent",{type:"mouseMoved",...await point(a,zoneCard)});
    await a.until("Boolean(document.querySelector('.duel-card-detail img'))", "Banished hover preview");
    await a.shot("banidas-controlador");
    await mouse(a,zoneCard,"right");
    await contains(a,menu,"Somente consulta");
    await count(a,menu + " button",2);
    await a.click("Fechar"); await count(a,menu,0);
    await viewport(b,[390,844,true]);
    await language(b,"pt-BR");
    await tap(b,other + " button");
    await contains(b,".zone-list",cardName);
    await tap(b,zoneCard);
    await contains(b,"#battle-inspector","Somente consulta");
    await b.shot("banidas-adversario");
    await hold(b,zoneCard);
    await contains(b,menu,"Somente consulta");
    await count(b,menu+" button",2);
    await contains(b,".duel-log","setor de banidas");

    for (const size of [[1366,768],[1920,1080],[2560,1440],[768,1024],[1024,768],
        [360,800,true],[390,844,true],[844,390,true]]) {
        await viewport(a,size);
        const { bad, overlaps, width, scrollWidth } = await boardGeometry(a);
        if (bad || overlaps.length || width !== scrollWidth) throw Error("Board geometry failed at " + size.slice(0,2));
    }
}
