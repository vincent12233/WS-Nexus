// WS Nexus synthetic monitor login transport
import {createInterface} from 'node:readline';
import {randomUUID} from 'node:crypto';
const input=createInterface({input:process.stdin});
input.once('line',line=>{
    const config=JSON.parse(line);
    const send=(state,fields)=>console.log('WSN1 '+JSON.stringify({state,...fields,sourceIdentity:'b'.repeat(64)}));
    send('online',{connectionId:randomUUID()});
    if(config.allGroups && !config.target && !config.pinnedGroup && config.watchGroups.length===0)
        send('directory',{result:'catalog',groups:[{id:'220022222@g.us',title:'新号码的群'}]});
});
