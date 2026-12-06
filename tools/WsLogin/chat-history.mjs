import {privateText} from './private-chat.mjs';

const user=/^([1-9]\d{6,14})(?::\d+)?@s\.whatsapp\.net$/;
const lid=/^\d+(?::\d+)?@lid$/;
const number=jid=>user.exec(jid??'')?.[1];
export async function directHistory(batch,lookup,deliver,active,allowed=()=>true,permits=()=>true) {
    const mappings=new Map(),directory=new Map();
    for(const item of batch.lidPnMappings??[]){
        if(lid.test(item.lid) && number(item.pn))mappings.set(item.lid,number(item.pn));
    }
    async function resolve(jid,alt){
        if(number(jid))return number(jid);
        if(!lid.test(jid))return;
        if(number(alt))mappings.set(jid,number(alt));
        if(!mappings.has(jid)){
            try{mappings.set(jid,number(await lookup(jid)));}catch{mappings.set(jid,undefined);}
        }
        return mappings.get(jid);
    }
    for(const chat of batch.chats??[]){
        if(!active())return;
        const phone=await resolve(chat.id,chat.pnJid);
        if(!phone || !await allowed(phone+'@s.whatsapp.net',chat.id))continue;
        directory.set(phone,{phone:'+'+phone,name:String(chat.displayName||chat.name||'').slice(0,160),at:Number(chat.conversationTimestamp)||0});
    }
    const all=[...directory.values()];
    for(let i=0;i<all.length && active();i+=100)deliver({people:all.slice(i,i+100).filter(r=>permits(r.phone.slice(1)+'@s.whatsapp.net')),texts:[]});
    // Keep even a batch of heavily escaped Unicode messages below the native IPC limit.
    let texts=[],length=0;
    for(const msg of batch.messages??[]){
        if(!active())return;
        const jid=msg.key?.remoteJid;
        const phone=await resolve(jid,msg.key?.remoteJidAlt);
        if(!phone || !await allowed(phone+'@s.whatsapp.net',jid,msg.messageTimestamp))continue;
        const row=privateText(msg,phone+'@s.whatsapp.net',lid.test(jid)?jid:'');
        if(!row)continue;
        const size=JSON.stringify(row).length;
        if(texts.length && (length+size>240000 || texts.length>=96)){deliver({people:[],texts:texts.filter(r=>permits(r.phone.slice(1)+'@s.whatsapp.net',null,r.at))});texts=[];length=0;}
        texts.push(row);length+=size;
    }
    if(texts.length && active())deliver({people:[],texts:texts.filter(r=>permits(r.phone.slice(1)+'@s.whatsapp.net',null,r.at))});
}
