import http from "node:http";
import {once} from "node:events";
export async function browserProxies(appPort){
  const parties={};
  async function make(name){
    const ledger={online:true,sockets:new Set(),closed:0,upgrades:0};
    const requestOptions=req=>({hostname:"127.0.0.1",port:appPort,method:req.method,path:req.url,headers:req.headers});
    const bridge=http.createServer((req,res)=>{
      if(!ledger.online && req.url.startsWith("/_blazor")){res.writeHead(503).end();return;}
      const upstream=http.request(requestOptions(req),re=>{res.writeHead(re.statusCode,re.headers);re.pipe(res);});
      upstream.on("error",()=>{if(!res.headersSent)res.writeHead(502);res.end();});
      req.pipe(upstream);
    });
    bridge.on("upgrade",(req,client,head)=>{
      if(!ledger.online){client.end("HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\n\r\n");return;}
      const request=http.request(requestOptions(req));
      request.on("error",()=>client.destroy());
      request.on("response",res=>{res.resume();client.destroy();});
      request.on("upgrade",(res,server,upstream)=>{
        if(!ledger.online){client.destroy();server.destroy();return;}
        ledger.upgrades++;
        let reply="HTTP/1.1 "+res.statusCode+" "+res.statusMessage+"\r\n";
        for(let i=0;i<res.rawHeaders.length;i+=2)reply+=res.rawHeaders[i]+": "+res.rawHeaders[i+1]+"\r\n";
        client.write(reply+"\r\n");
        if(upstream.length)client.write(upstream);
        if(head.length)server.write(head);
        const pair=[client,server];
        ledger.sockets.add(pair);
        function clean(){ledger.sockets.delete(pair);client.destroy();server.destroy();}
        for(const socket of pair){socket.on("close",clean);socket.on("error",clean);}
        client.pipe(server).pipe(client);
      });
      request.end();
    });
    bridge.listen(0,"127.0.0.1");
    await once(bridge,"listening");
    parties[name]={ledger,bridge,base:"http://127.0.0.1:"+bridge.address().port};
  }
  await Promise.all([make("a"),make("b")]);
  const control=http.createServer((req,res)=>{
    const [,key,operation]=req.url.split("/");
    if(!(key in parties)){res.writeHead(404).end();return;}
    const ledger=parties[key].ledger;
    if(operation==="off"){
      ledger.online=false;
      for(const pair of ledger.sockets){ledger.closed++;for(const socket of pair)socket.destroy();}
    }
    if(operation==="on")ledger.online=true;
    res.setHeader("Content-Type","application/json");
    res.end(JSON.stringify({active:ledger.sockets.size,closed:ledger.closed,upgrades:ledger.upgrades}));
  });
  control.listen(0,"127.0.0.1");
  await once(control,"listening");
  return {
    a:parties.a.base,b:parties.b.base, control:"http://127.0.0.1:"+control.address().port,
    close(){
      for(const {bridge,ledger} of Object.values(parties)){
        for(const pair of ledger.sockets)for(const socket of pair)socket.destroy();
        bridge.close(); bridge.closeAllConnections();
      }
      control.close(); control.closeAllConnections();
    }
  };
}
