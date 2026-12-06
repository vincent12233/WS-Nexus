// Only the selected one-to-one conversation crosses the native application's stdio boundary.
const base=jid=>typeof jid==='string'?jid.replace(/:\d+(?=@)/,''):'';
export function privateText(item,peer,lid) {
    const key=item?.key;
    const address=base(key?.remoteJid), alt=base(key?.remoteJidAlt);
    if(address!==peer && !(address.endsWith('@lid') && (address===lid || alt===peer)))return;
    if(address.endsWith('@lid') && alt.endsWith('@s.whatsapp.net') && alt!==peer)return;
    if(!key.id || key.id.length>160 || typeof key.fromMe!=='boolean')return;
    const body=item.message?.conversation ?? item.message?.extendedTextMessage?.text;
    const at=Number(item.messageTimestamp);
    if(typeof body!=='string' || !body.trim() || body.length>65536 || !Number.isSafeInteger(at) || at<=0)return;
    return {phone:'+'+peer.split('@')[0],key:key.id,body,outgoing:key.fromMe,at};
}

export function privateChannel(phone,seed,emit,active,autoBackfill=()=>true,permits=()=>true) {
    if(!/^\+[1-9]\d{6,14}$/.test(phone))throw Error('invalid conversation');
    const peer=phone.slice(1)+'@s.whatsapp.net';
    let lid='',socket,oldest=seed??null,requested='',loading=false,historyTimer,online=false;
    // WhatsApp keys captured for recent messages, so a read receipt uses the same JID the message arrived on.
    const keys=new Map();
    const same=value=>!!value && (base(value)===peer || (lid && base(value)===lid));
    const status=value=>{if(active())emit('private-history',{phone,result:value});};
    function record(item,notify=false){
        const row=privateText(item,peer,lid);
        if(!row || !active() || !permits(peer,lid,row.at))return;
        const key=item.key;
        if(keys.size>=512)keys.delete(keys.keys().next().value);
        keys.set(row.key,{remoteJid:base(key.remoteJid)||peer,id:key.id,...(key.participant?{participant:key.participant}:{})});
        emit('private-text',{...row,notify});
        if(!oldest || oldest.at>row.at)oldest={key:row.key,at:row.at,outgoing:row.outgoing};
        return row;
    }
    async function history(){
        if(!online || !oldest || loading || !active() || !permits(peer,lid,oldest.at))return;
        loading=true;
        try{
            requested=await socket.fetchMessageHistory(50,{remoteJid:peer,fromMe:oldest.outgoing,id:oldest.key},oldest.at*1000);
            if(!active())return;
            status('requested');
            historyTimer=setTimeout(()=>{loading=false;requested='';status('timeout');},45000);
            historyTimer.unref();
        }catch{loading=false;requested='';status('error');}
    }
    return {
        matches:same,
        ignore(jid,me){return !(same(jid) || (me && [me.id,me.lid].some(id=>id && base(id)===base(jid))));},
        allowHistory(msg,onDemand){return !!requested && msg.syncType===onDemand && msg.peerDataRequestSessionId===requested;},
        attach(sock){socket=sock;},
        messages(messages,verifiedLid,notify=false){
                if(verifiedLid)lid=base(verifiedLid);
                if(!active())return;
                const hadAnchor=!!oldest;
                for(const item of messages)record(item,notify);
                if(!hadAnchor && oldest && autoBackfill())void history();
        },
        historyBatch(batch){
                if(!active() || !requested || batch.peerDataRequestSessionId!==requested)return;
                clearTimeout(historyTimer);requested='';loading=false;
                const prior=oldest?.at;
                for(const item of batch.messages??[])record(item);
                if((batch.messages?.length??0)>=50 && oldest?.at<prior)void history();
                else status('returned');
        },
        async open(){
            online=true;
            try{lid=base(await socket.signalRepository.lidMapping.getLIDForPN(peer));}catch{/* PN addressing remains available. */}
            if(!active())return;
            if(oldest && autoBackfill())await history();else if(!oldest)status('anchor');
        },
        close(){online=false;clearTimeout(historyTimer);},
        async command(cmd){
            if(!online || !active() || cmd.phone!==phone)throw Error('conversation unavailable');
            if(cmd.action==='history'){if(cmd.anchor && (!oldest || cmd.anchor.at<oldest.at))oldest=cmd.anchor;if(oldest)await history();else status('anchor');return;}
            if(cmd.action==='read'){
                if(!Array.isArray(cmd.ids) || cmd.ids.length<1 || cmd.ids.length>100 ||
                    !cmd.ids.every(id=>typeof id==='string' && id.length>0 && id.length<=160))throw Error('invalid read');
                await socket.readMessages(cmd.ids.map(id=>keys.get(id) ?? {remoteJid:peer,id}));
                // Acknowledge only after WhatsApp accepted the receipt, so the pending batch is not dropped early.
                if(active() && typeof cmd.id==='string' && cmd.id.length<=64)emit('private-read',{id:cmd.id});
                return;
            }
            if(cmd.action!=='send' || !/^[A-F0-9]{32}$/.test(cmd.id) || typeof cmd.text!=='string' ||
                !cmd.text.trim() || cmd.text.length>16000)throw Error('invalid send');
            // From here on the request may have reached WhatsApp, so a failure is reported as unconfirmed rather than unsent.
            cmd.dispatched=true;
            const sent=await socket.sendMessage(peer,{text:cmd.text},{messageId:cmd.id});
            if(!active())return;
            if(sent?.key?.id!==cmd.id || sent.key.fromMe!==true || !record(sent))throw Error('unconfirmed send');
            if(autoBackfill() && !requested && oldest && oldest.key===sent.key.id)void history();
            emit('private-sent',{id:cmd.id});
        }
    };
}
