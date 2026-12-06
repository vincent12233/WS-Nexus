import test from 'node:test';
import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {archiveGate} from './archive.mjs';
import {directHistory} from './chat-history.mjs';
import {mediaInbox} from './media.mjs';

const phone='+12025550112',peer=phone.slice(1)+'@s.whatsapp.net',lid='1122@lid';
const other='12025550113@s.whatsapp.net',group='12345@g.us';
test('snapshot, live precedence, LID mapping, reconnect cutoff and account isolation',()=>{
    let rows=[];
    const gate=archiveGate([],value=>rows=value,()=>100);
    assert.equal(gate.permits(peer),false);
    gate.observe({id:peer,archived:false},true);
    assert.equal(gate.permits(peer),false);
    gate.observe({id:group,archived:true});
    gate.snapshot([lid]);
    assert.equal(gate.permits(group),false);
    assert.equal(gate.permits(peer,lid,150),false);
    gate.observe({id:peer,archived:false},true);
    assert.equal(gate.permits(peer,lid,150),false);
    gate.observe({id:peer,archived:false});
    gate.flush();
    const restarted=archiveGate(rows);
    restarted.link(lid,peer);
    restarted.snapshot([group]);
    assert.equal(restarted.permits(peer,lid,100),false);
    assert.equal(restarted.permits(peer,lid,101),true);
    const separate=archiveGate();separate.snapshot([]);
    assert.equal(separate.permits(group),true);
});

test('history filters both archived directory entries and message bodies',async()=>{
    const gate=archiveGate();gate.snapshot([peer]);
    const messages=[peer,other].map(remoteJid=>({key:{id:'one',fromMe:false,remoteJid},
        message:{conversation:'synthetic'},messageTimestamp:100}));
    const batches=[];
    await directHistory({chats:[{id:peer},{id:other}],messages},async()=>'',b=>batches.push(b),()=>true,gate.permits,gate.permits);
    for(const key of ['people','texts'])assert.deepEqual(batches.flatMap(b=>b[key].map(item=>item.phone)),['+12025550113']);
});

const bytes=Buffer.from('synthetic payload');
const message={fileLength:bytes.length,fileSha256:createHash('sha256').update(bytes).digest(),caption:'sample'};
const item=content=>({key:{id:'sample',fromMe:false},messageTimestamp:120,message:content});
for(const [field,wire] of [['imageMessage','image'],['audioMessage','audio'],['documentWithCaptionMessage','document'],['stickerMessage','sticker'],['videoMessage','video']]){
    test('receive '+wire+' with intact bytes and caption',async()=>{
        const events=[];
        const media=mediaInbox((type,data)=>events.push({type,...data}),async function*(_,kind){assert.equal(kind,wire);yield bytes;},()=>true);
        media.offer(item({[field]:wire==='document'?{message:{documentMessage:message}}:message}),phone,true);
        await media.take(events[0].token,true);
        assert.equal(events.at(-1).type,'private-media');
        assert.equal(events.at(-1).caption,'sample');
        assert.deepEqual(Buffer.from(events.at(-1).data,'base64'),bytes);
    });
}
test('archive before or during attachment download suppresses bytes',async()=>{
    const gate=archiveGate();gate.snapshot([]);
    const events=[];let calls=0;
    const media=mediaInbox((type,data)=>events.push({type,...data}),async function*(){
        calls++;yield bytes.subarray(0,2);
        gate.observe({id:peer,archived:true});yield bytes.subarray(2);
    },()=>true,row=>gate.permits(peer,null,row.at));
    media.offer(item({audioMessage:message}),phone);
    await media.take(events[0].token,true);
    media.offer(item({imageMessage:message}),phone);
    assert.equal(calls,1);
    assert.deepEqual(events.map(e=>e.type),['private-media-offer']);
});
