import test from 'node:test';
import assert from 'node:assert/strict';
import {directHistory} from './chat-history.mjs';

test('directory creates existing direct threads without a first live message; mixed history is scoped',async()=>{
    const peer='12025550121@s.whatsapp.net',alias='12345@lid',chunks=[];
    const key={remoteJid:alias,id:'same',fromMe:false};
    await directHistory({lidPnMappings:[{lid:alias,pn:peer}],
        chats:[{id:alias,name:'Sample'},{id:'987654@g.us'},{id:'status@broadcast'}],
        messages:[{key,messageTimestamp:100,message:{conversation:'fixture'}},
            {key:{...key,remoteJid:'987654@g.us'},get message(){throw Error('group body accessed');}}]},
        async()=>{throw Error('unexpected mapping request');},p=>chunks.push(p),()=>true);
    assert.deepEqual(chunks[0].people,[{phone:'+12025550121',name:'Sample',at:0}]);
    assert.equal(chunks[1].texts[0].key,'same');
    assert.equal(chunks[1].texts.length,1);
});
test('cancelled or unresolved scope cannot produce texts',async()=>{
    const result=[];
    const batch={chats:[{id:'223344@lid'}],messages:[{key:{remoteJid:'223344@lid'},get message(){throw Error('unresolved body');}}]};
    await directHistory(batch,async()=>null,p=>result.push(p),()=>true);
    await directHistory(batch,async()=>null,p=>result.push(p),()=>false);
    assert.deepEqual(result,[]);
});
