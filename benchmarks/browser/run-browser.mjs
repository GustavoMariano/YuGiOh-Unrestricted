import fs from "node:fs";
import {fileURLToPath} from "node:url";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { DatabaseSync } from "node:sqlite";
import net from "node:net"; import {browserProxies} from "./browser-proxy.mjs";
const [dir,root,edge]=process.argv.slice(2);
const wait=ms=>new Promise(r=>setTimeout(r,ms));
async function port(){
  const socket=net.createServer();
  socket.listen(0,"127.0.0.1");
  await once(socket,"listening");
  const value=socket.address().port;
  await new Promise(resolve=>socket.close(resolve));
  return value;
}
const applicationPort=await port(), debugPort=await port();
const base="http://127.0.0.1:"+applicationPort;
const diagnostics=fs.openSync(dir+"/browser-host.log","a");
function app(operator){
  return spawn("dotnet",[root+"/YuGiOh-Unrestricted/bin/Release/net10.0/YuGiOh-Unrestricted.dll","--urls",base],{
    cwd:root+"/YuGiOh-Unrestricted", windowsHide:true, stdio:["ignore",diagnostics,diagnostics],
    env:{...process.env, ASPNETCORE_ENVIRONMENT:"Development",Authentication__GameHubOrigin:base,ConnectionStrings__Default:"Data Source="+dir+"/browser.sqlite;Foreign Keys=True",Catalog__OperatorIds__0:operator??"",DuelRuntime__RetentionSeconds:"12",DuelRuntime__SweepSeconds:"1",DuelRuntime__ReconnectingSeconds:"3"}
  });
}
async function reachable(url){
  for(let i=0;i<80;i++){
    try{const response=await fetch(url);if(response.ok)return response;}catch{}
    await wait(200);
  }
  throw new Error("Não foi possível abrir a superfície isolada.");
}
async function close(child){
  if(child && child.exitCode===null && child.signalCode===null){const ended=once(child,"exit");child.kill();await ended;}
}
let web, chromium, proxy;
const nickname="DuelOperator", password="Synthetic browser "+crypto.randomUUID();
try{
  web=app();
  const login=await reachable(base+"/login");
  const cookie=login.headers.getSetCookie().map(item=>item.split(";")[0]).join("; ");
  const token=(await login.text()).match(/name="__RequestVerificationToken" value="([^"]+)"/)?.[1];
  const registration=await fetch(base+"/auth/register",{method:"POST",redirect:"manual",headers:{cookie},body:new URLSearchParams({nickname,password,__RequestVerificationToken:token})});
  if(registration.status!==302)throw Error("Cadastro do operador sintético falhou.");
  const db=new DatabaseSync(dir+"/browser.sqlite");
  db.exec("BEGIN");
  const add=db.prepare("INSERT INTO Cards(Id,CardId,Name,Type,Description,ImageUrl) VALUES(?,?,?,?,?,?)");
  const art = ["#285978", "#69477b", "#845d37"].map((color, index) => {
    const svg = [
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 180 252">',
      '<rect x="2" y="2" width="176" height="248" rx="9" fill="' + color + '" stroke="#dfbd87" stroke-width="4"/>',
      '<rect x="14" y="14" width="152" height="224" rx="5" fill="none" stroke="#dfbd87"/>',
      '<circle cx="90" cy="100" r="47" fill="#f1e4bd"/>',
      '<path d="M90 60L132 123H48Z" fill="' + color + '"/>',
      '<text x="90" y="190" text-anchor="middle" font-family="sans-serif" font-size="22" fill="white">Fixture ' + (index + 1) + '</text></svg>'
    ].join("");
    return "data:image/svg+xml;base64," + Buffer.from(svg).toString("base64");
  });
  for(let i=1;i<=1000;i++)add.run(crypto.randomUUID().toUpperCase(),500000+i,"Browser synthetic item "+String(i).padStart(5,"0"),i%3,"Synthetic large fixture",art[i%3]);
  db.exec("COMMIT");
  const row=db.prepare("SELECT Id FROM Users WHERE Nickname=?").get(nickname);
  db.close();
  if(!row)throw Error("Operador sintético ausente.");
  fs.writeFileSync(dir+"/browser-operator.json",JSON.stringify({nickname,password,id:row.Id}));
  await close(web);
  web=app(row.Id);
  await reachable(base+"/login");
  chromium=spawn(edge,["--headless=new","--disable-gpu","--disable-extensions","--disable-background-networking",
    "--no-first-run","--remote-debugging-port="+debugPort,"--user-data-dir="+dir+"/edge-profile","about:blank"],{
    windowsHide:true,stdio:"ignore"
  });
  await reachable("http://127.0.0.1:"+debugPort+"/json/version");
  fs.mkdirSync(dir+"/screenshots",{recursive:true});
  proxy=await browserProxies(applicationPort); const automation=spawn(process.execPath,[fileURLToPath(new URL("./browser-check.mjs",import.meta.url)),dir,dir],{
    env:{...process.env,YGO_BROWSER_BASE:base,YGO_BROWSER_A:proxy.a,YGO_BROWSER_B:proxy.b,YGO_BROWSER_NET:proxy.control,YGO_BROWSER_DEBUG:"http://127.0.0.1:"+debugPort},
    stdio:"inherit",windowsHide:true
  });
  const [exit]=await once(automation,"exit");
  if(exit!==0)process.exitCode=1;
  const result=JSON.parse(fs.readFileSync(dir+"/smoke.json","utf8"));
  for(const scenario of result)console.log(scenario.id+": "+scenario.result+(scenario.detail?" ("+scenario.detail+")":""));
  if(result.some(x=>x.result!=="ok"))process.exitCode=1;
}finally{
  await close(chromium);proxy?.close();
  await close(web);
  fs.closeSync(diagnostics);
  if(fs.existsSync(dir+"/browser-operator.json"))fs.unlinkSync(dir+"/browser-operator.json");
}
