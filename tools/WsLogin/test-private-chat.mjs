import test from 'node:test';
import assert from 'node:assert/strict';
import {privateChannel,privateText} from './private-chat.mjs';
const phone='+12025550121',peer='12025550121@s.whatsapp.net';
const item=(id,body,fromMe=false,at=100)=>({key:{remoteJid:peer,id,fromMe},messageTimestamp:at,message:{conversation:body}});
test('reject group, third-party, status, media and view-once before text storage',()=>{
    for(const remoteJid of ['123@g.us','status@broadcast','99999999@s.whatsapp.net','1001@lid']){
        assert.equal(privateText({key:{remoteJid},get message(){throw Error('out-of-scope body')}},peer,''),undefined);
    }
    const sample=item('a','hello');
    assert.equal(privateText({...sample,message:{viewOnceMessage:{message:sample.message}}},peer,''),undefined);
    assert.equal(privateText({...sample,key:{...sample.key,remoteJid:'1001@lid',remoteJidAlt:peer}},peer,'').phone,phone);
});
test('only matching on-demand history; send returns through the same capture path',async()=>{
    let calls=0;const emitted=[];
    const c=privateChannel(phone,null,(state,payload)=>emitted.push({state,...payload}),()=>true);
    c.attach({signalRepository:{lidMapping:{getLIDForPN:async()=>''}},
        fetchMessageHistory:async(count,key,time)=>{assert.equal(count,50);assert.equal(key.remoteJid,peer);assert.equal(time,100000);return 'request-1';},
        sendMessage:async(jid,{text},{messageId})=>{calls++;assert.equal(jid,peer);return item(messageId,text,true,105);}});
    await c.open();c.messages([item('anchor','incoming')]);await new Promise(resolve=>setImmediate(resolve));
    assert.equal(c.allowHistory({syncType:6,peerDataRequestSessionId:'other'},6),false);
    assert.equal(c.allowHistory({syncType:6,peerDataRequestSessionId:'request-1'},6),true);
    c.historyBatch({peerDataRequestSessionId:'wrong',messages:[item('bad','wrong')]});
    c.historyBatch({peerDataRequestSessionId:'request-1',messages:[item('past','older',false,90)]});
    const id='A'.repeat(32);
    await assert.rejects(c.command({phone:'+12025550199',action:'send',id,text:'wrong'}));
    await c.command({phone,action:'send',id,text:'outgoing'});
    assert.deepEqual(emitted.filter(x=>x.state==='private-text').map(x=>[x.key,x.outgoing]),[['anchor',false],['past',false],[id,true]]);
    assert.equal(calls,1);assert.equal(emitted.at(-1).state,'private-sent');c.close();
});

test('opening a conversation sends WhatsApp read receipts with the captured keys',async()=>{
    const read=[],events=[];const c=privateChannel(phone,null,(name,data)=>events.push([name,data]),()=>true);
    const sock={signalRepository:{lidMapping:{getLIDForPN:async()=>''}},readMessages:async list=>read.push(...list)};
    c.attach(sock);await c.open();
    c.messages([item('read-me','incoming')]);
    const receiptId='R'.repeat(32);
    await c.command({phone,action:'read',ids:['read-me','unknown'],id:receiptId});
    assert.deepEqual(read,[{remoteJid:peer,id:'read-me'},{remoteJid:peer,id:'unknown'}]);
    assert.deepEqual(events.filter(([name])=>name==='private-read').map(([,data])=>data.id),[receiptId]);
    await c.command({phone,action:'read',ids:Array.from({length:100},(_,i)=>'z'+i),id:'Q'.repeat(32)});
    assert.deepEqual(events.filter(([name])=>name==='private-read').map(([,data])=>data.id),[receiptId,'Q'.repeat(32)]);
    read.length=0;
    await assert.rejects(c.command({phone,action:'read',ids:['x'.repeat(161)]}));
    await assert.rejects(c.command({phone,action:'read',ids:[]}));
    await assert.rejects(c.command({phone,action:'read',ids:Array.from({length:101},(_,i)=>'id'+i)}));
    await assert.rejects(c.command({phone:'+12025550199',action:'read',ids:['read-me']}));
    c.close();
});

test('a rejected read never acknowledges the batch',async()=>{
    const events=[];const c=privateChannel(phone,null,(name,data)=>events.push([name,data]),()=>true);
    c.attach({readMessages:async()=>{throw Error('rejected');}});await c.open();
    await assert.rejects(c.command({phone,action:'read',ids:['read-me'],id:'A'.repeat(32)}));
    assert.equal(events.some(([name])=>name==='private-read'),false);
    c.close();
});

test('concurrent devices keep independent send sockets, incoming events and captured echoes',async()=>{
    const records=[],sockets=[];
    const accounts=['A','B'];
    const channels=accounts.map(owner=>{
        const c=privateChannel(phone,null,(state,payload)=>{if(state==='private-text')records.push([owner,payload.key,payload.body]);},()=>true);
        c.attach({signalRepository:{lidMapping:{getLIDForPN:async()=>''}},fetchMessageHistory:async()=>'history-'+owner,
            sendMessage:async(jid,{text},{messageId})=>{sockets.push(owner);return item(messageId,text,true,103);}});
        return c;
    });
    await Promise.all(channels.map(c=>c.open()));
    channels.forEach((c,i)=>c.messages([item('same-id','收件 '+accounts[i])]));
    await Promise.all(channels.map((c,i)=>c.command({phone,action:'send',id:accounts[i].repeat(32),text:'答复 '+accounts[i]})));
    assert.deepEqual(sockets,['A','B']);
    assert.ok(records.some(x=>x[0]==='A' && x[2]==='答复 A') && records.some(x=>x[0]==='B' && x[2]==='答复 B'));
    assert.deepEqual(records.filter(x=>x[1]==='same-id').map(x=>x[2]),['收件 A','收件 B']);
    channels.forEach(c=>c.close());
});

test('outgoing confirmation must match the requested peer, direction and message ID',async()=>{
    const events=[],id='C'.repeat(32),c=privateChannel(phone,null,(name,data)=>events.push([name,data]),()=>true,()=>false);
    let reply;
    c.attach({sendMessage:async()=>reply});await c.open();
    for(const key of [{id:'wrong',remoteJid:peer,fromMe:true},{id,remoteJid:peer,fromMe:false},
        {id,remoteJid:'12025550999@s.whatsapp.net',fromMe:true}]){
        reply={...item(id,'draft',true),key};
        await assert.rejects(c.command({phone,action:'send',id,text:'draft'}));
    }
    assert.equal(events.some(([name])=>name==='private-text' || name==='private-sent'),false);
    c.close();
});
