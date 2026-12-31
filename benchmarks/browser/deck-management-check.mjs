import { DatabaseSync } from "node:sqlite";
import { language, tap, viewport } from "./frontend-check.mjs";

export async function manageDecks(ui, path) {
    const db = new DatabaseSync(path);
    try {
        const add = db.prepare("INSERT INTO Cards(Id, CardId, Name, Type, Level, Attack, Defense, Description, ImageUrl) VALUES(?,?,?,?,?,?,?,?,?)");
        for (let i = 0; i < 55; i++) add.run(crypto.randomUUID().toUpperCase(), 320000+i,
            "Filtro Fixture " + String(i).padStart(2,"0"),0,4,500+i,600-i,"Synthetic test description","");
        add.run(crypto.randomUUID().toUpperCase(), 320060, "A Filtro Fixture Trap",2,null,null,null,"Synthetic test description","");
        add.run(crypto.randomUUID().toUpperCase(), 320061, "Filtro Fixture Outside",0,5,1000,900,"Synthetic test description","");
    } finally { db.close(); }
    await viewport(ui,[1440,960]);
    await ui.go("/decks","Create new deck");
    await ui.click("Create new deck");
    await ui.includes("No cards in this deck yet.");
    const editor = await ui.ev("location.pathname");
    const filtered = editor+"?q=Filtro+Fixture&level=3&atk=500&sort=AttackDescending&search=1";
    const names = "[...document.querySelectorAll('.catalog-card strong')].map(e=>e.textContent.trim())";
    await ui.go(filtered,"Search Results");
    await ui.until(names+".at(0)==='Filtro Fixture 54'", "ATK descending and combined filters");
    await ui.click("Next page");
    await ui.until(names+".length===6 && "+names+".at(-1)==='A Filtro Fixture Trap'", "Second page and trap after monsters");
    await ui.shot("filtros-paginacao");
    await ui.ev("document.querySelector('.catalog-card form button').click()");
    await ui.includes("× 1");
    await ui.until("new URLSearchParams(location.search).get('page')==='2' && new URLSearchParams(location.search).get('atk')==='500'", "Composition edit preserves filters");
    await ui.ev("const f=document.querySelector('.catalog-search');f.elements.sort.value='Attack';f.requestSubmit();");
    await ui.until("!new URLSearchParams(location.search).has('page') && "+names+".at(0)==='Filtro Fixture 00'", "New sort resets page");
    await ui.until("document.readyState==='complete' && Boolean(window.unrestricted)", "Editor scripts ready");
    await ui.ev("const type=document.querySelector('#catalog-type');type.value='Spell';type.dispatchEvent(new Event('change',{bubbles:true}));");
    await ui.until("document.querySelector('#catalog-level').disabled && document.querySelector('#catalog-atk').disabled", "Numeric ranges disabled for spells");
    await ui.click("Clear filters");
    await ui.until("!new URLSearchParams(location.search).has('atk') && !new URLSearchParams(location.search).has('sort')", "Filters cleared");
    await ui.includes("× 1");

    await viewport(ui,[390,844,true]);
    await ui.go(filtered,"Search Results");
    await language(ui,"pt-BR");
    await tap(ui,".catalog-card [data-card-detail]");
    await ui.until("Boolean(document.querySelector('dialog[open]'))", "Mobile card dialog");
    await ui.until("(()=>{const b=document.querySelector('[data-close-detail]');return b.textContent.trim()==='Fechar' && getComputedStyle(b).whiteSpace==='nowrap';})()", "Fechar stays on one line");
    await ui.shot("detalhes-mobile");
    await tap(ui,"[data-close-detail]");
    await language(ui,"en");
    await viewport(ui,[1440,960]);
    await ui.go("/decks","Deck 1");
    await ui.click("Delete");
    await ui.includes("Delete deck Deck 1?");
    await ui.shot("confirmar-exclusao");
    await ui.click("Cancel");
    await ui.includes("Deck 1");
    await ui.click("Delete");
    await ui.click("Confirm deletion");
    await ui.includes("No decks yet");
    await ui.includes("Create new deck");
}
