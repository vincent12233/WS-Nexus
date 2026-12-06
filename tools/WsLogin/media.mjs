import {createHash,randomUUID} from 'node:crypto';

export const limit=8*1024*1024;
const fields={image:'imageMessage',document:'documentMessage',audio:'audioMessage'};
const incoming={imageMessage:['image','image','图片.jpg','image/jpeg'],documentMessage:['document','document','附件','application/octet-stream'],
    audioMessage:['audio','audio','语音.ogg','audio/ogg'],videoMessage:['document','video','视频.mp4','video/mp4'],
    stickerMessage:['image','sticker','贴图.webp','image/webp']};
export function mediaInbox(emit,download,active,permits=()=>true){
    const pending=new Map();
    let queue=Promise.resolve();
    function offer(item,phone,notify=false){
        if(!active())return;
        const k=item?.key,at=Number(item?.messageTimestamp);
        if(!k?.id || k.id.length>160 || typeof k.fromMe!=='boolean' || !Number.isSafeInteger(at) || at<=0)return;
        const content=item.message?.documentWithCaptionMessage?.message??item.message;
        for(const [field,[kind,downloadType,fallback,mime]] of Object.entries(incoming)){
            const msg=content?.[field];
            if(!msg || msg.viewOnce)continue;
            const size=Number(msg.fileLength);
            if(!Number.isSafeInteger(size) || size<1 || size>limit){emit('private-media-error',{phone,reason:'size'});return;}
            if(pending.size>=256){emit('private-media-error',{phone,reason:'busy'});return;}
            const token=randomUUID();
            const row={phone,notify,key:k.id,outgoing:k.fromMe,at,kind,name:(msg.fileName||fallback).slice(0,160),
                mime:(msg.mimetype||mime).slice(0,120),caption:String(msg.caption??'').slice(0,2048)};
            if(!permits(row))return;
            pending.set(token,{msg,row,size,downloadType});
            emit('private-media-offer',{token,phone,key:k.id});
            return;
        }
    }
    function take(token,allow){
        const entry=pending.get(token);pending.delete(token);
        if(!entry || !allow)return;
        queue=queue.then(async()=>{
            if(!active() || !permits(entry.row))return;
            const {row,msg,size,downloadType}=entry;
            try{
                const parts=[];let total=0;
                for await(const chunk of await download(msg,downloadType)){
                    if(!active() || !permits(row))return;
                    total+=chunk.length;if(total>size)throw Error('length');
                    parts.push(chunk);
                }
                const bytes=Buffer.concat(parts);
                if(total!==size || !createHash('sha256').update(bytes).digest().equals(Buffer.from(msg.fileSha256??[])))throw Error('integrity');
                if(active() && permits(row))emit('private-media',{...row,data:bytes.toString('base64')});
            }catch{if(active() && permits(row))emit('private-media-error',{phone:row.phone,reason:'download'});}
        });
        return queue;
    }
    return {offer,take,clear:()=>pending.clear()};
}

export async function sendMedia(socket,cmd){
    if(!/^[A-F0-9]{32}$/.test(cmd.id) || !/^\+[1-9]\d{6,14}$/.test(cmd.phone) || !Object.hasOwn(fields,cmd.kind) ||
        typeof cmd.data!=='string' || cmd.data.length>4*Math.ceil(limit/3) || typeof cmd.name!=='string' || cmd.name.length>160 ||
        typeof cmd.mime!=='string' || cmd.mime.length>120)throw Error('invalid attachment');
    const bytes=Buffer.from(cmd.data,'base64');
    if(!bytes.length || bytes.length>limit)throw Error('invalid attachment length');
    const content={[cmd.kind]:bytes,mimetype:cmd.mime};
    if(cmd.kind==='audio')content.ptt=true;
    if(cmd.kind==='document')content.fileName=cmd.name;
    const peer=cmd.phone.slice(1)+'@s.whatsapp.net';
    const result=await socket.sendMessage(peer,content,{messageId:cmd.id});
    if(result?.key?.id!==cmd.id || result.key.fromMe!==true || result.key.remoteJid!==peer || !result.message?.[fields[cmd.kind]])throw Error('unconfirmed attachment');
    return Number(result.messageTimestamp);
}
