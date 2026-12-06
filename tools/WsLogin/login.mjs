import {createInterface} from 'node:readline';
import {makeSocket} from '@whiskeysockets/baileys/lib/Socket/socket.js';
import makeWASocket,{DEFAULT_CONNECTION_CONFIG,DisconnectReason,Browsers,proto} from '@whiskeysockets/baileys';
import QRCode from 'qrcode';
import pino from 'pino';
import {archiveGate,archiveSnapshot} from './archive.mjs';
import {openAuth,inboxIdentity} from './auth.mjs';
import {findTargetGroup,joinedDirectory} from './directory.mjs';

import {randomUUID} from 'node:crypto';
import {directHistory} from './chat-history.mjs';
import {privateChannel,privateText} from './private-chat.mjs';
import {mediaInbox,sendMedia} from './media.mjs';
import {downloadContentFromMessage} from '@whiskeysockets/baileys';
import {readRoster,membershipNotice,liveGroupSpeech} from './members.mjs';

// Keep library diagnostics off the machine-readable channel, including during session rotation.
console.log=console.info=console.debug=(...args)=>console.error(...args);
const input=createInterface({input:process.stdin,terminal:false});
const emit=(state,fields={})=>{
    const source=inboxIdentity(auth?.state.creds.me,socket?.user);
    return process.stdout.write('WSN1 '+JSON.stringify({state,...fields,sourceIdentity:source})+'\n');
};
let groupChat=false,allGroups=false,pinnedGroup='',mediaEnabled=false,privateMode=false,accountHistory=false,discover=false,scopes=[],control,targetTitle,watchSelection=new Map(),socket,timer,auth,stopped=false,revision=0,retries=0;
function stop(){
    if(stopped)return;
    stopped=true;
    clearTimeout(timer);
    socket?.end(undefined);
    input.close();
    process.exit(0);
}
function fail(state){if(!stopped)emit(state);stop();}
process.on('uncaughtException',()=>fail('failed'));
process.on('unhandledRejection',()=>fail('failed'));
input.on('close',stop);
let lastHistoryReceived=0;
function connect(){
    const connectionId=randomUUID();
    const chats=new Map();
    const inbox=privateMode || groupChat;
    const archive=archiveGate(auth.archive(),auth.saveArchive);
    let archiveWork,archiveRetry,finishArchiveAttempt;
    const firstArchiveAttempt=new Promise(resolve=>{finishArchiveAttempt=resolve;});
    const transportLive=()=>!stopped && socket===current;
    async function syncArchive(){
        if(!inbox || archive.ready || !transportLive())return;
        if(archiveWork)return archiveWork;
        archiveWork=(async()=>{
            try{
                const blocked=await archiveSnapshot(current,auth.state,transportLive);
                if(!transportLive())return;
                archive.snapshot(blocked);emit('archive-ready');
                if(canSync())void requestDirectory(true);
            }catch{
                if(transportLive()){
                    emit('archive-wait');
                    archiveRetry=setTimeout(()=>void syncArchive(),30000);archiveRetry.unref();
                }
            }
        })().finally(()=>{archiveWork=undefined;finishArchiveAttempt();});
        return archiveWork;
    }
    async function allowed(jid,alt,at){
        archive.link(jid,alt);
        if(!archive.ready)await (archiveWork??firstArchiveAttempt);
        if(!transportLive())return false;
        if(archive.needsAlias(jid)){
            try{
                const mapping=current.signalRepository.lidMapping;
                archive.link(jid,jid.endsWith('@lid')?await mapping.getPNForLID(jid):await mapping.getLIDForPN(jid));
            }catch{/* Keep unresolved aliases out of collection. */}
        }
        return transportLive() && archive.permits(jid,alt,at);
    }
    let online=false;
    let recentRequest=0,requestId='',responseTimer,bootstrapTimer,requestPending=false;
    let historyWork=Promise.resolve();
    const ht=proto.HistorySync.HistorySyncType;
    const canSync=()=>privateMode && accountHistory && discover;
    const directoryType=type=>[ht.INITIAL_BOOTSTRAP,ht.RECENT,ht.FULL].includes(type);
    const currentRequest=msg=>requestId && msg.fullHistorySyncOnDemandRequestMetadata?.requestId===requestId;
    async function requestDirectory(automatic){
        if(!transportLive() || !online || !canSync() || requestPending || Date.now()-recentRequest<15000)return;
        if(automatic){
            // Give the phone's unsolicited initial history time to arrive before requesting another copy.
            if(bootstrapTimer)return;
            bootstrapTimer=setTimeout(()=>{bootstrapTimer=undefined;void fetchDirectory(true);},30000);
            bootstrapTimer.unref();return;
        }
        await fetchDirectory(false);
    }
    async function fetchDirectory(automatic){
        if(!transportLive() || !online || !canSync() || requestPending || !archive.ready || Date.now()-recentRequest<15000)return;
        recentRequest=Date.now();
        // Catch up incremental chat changes after each connection, including a brief reconnect.
        current.resyncAppState(['regular','regular_low','regular_high'],false).catch(()=>{
            if(socket===current && canSync())emit('private-sync',{result:'directory-error'});
        });
        if(automatic && Date.now()-Math.max(lastHistoryReceived,auth.historyRequested())<15*60*1000)return;
        clearTimeout(bootstrapTimer);bootstrapTimer=undefined;
        auth.markHistoryRequested(Date.now());
        requestPending=true;
        requestId=randomUUID();
        emit('private-sync',{result:'requested'});
        clearTimeout(responseTimer);
        responseTimer=setTimeout(()=>{requestPending=false;if(socket===current && canSync())emit('private-sync',{result:'timeout'});},45000);
        responseTimer.unref();
        try{
            await current.sendPeerDataOperationMessage({
                peerDataOperationRequestType:proto.Message.PeerDataOperationRequestType.FULL_HISTORY_SYNC_ON_DEMAND,
                fullHistorySyncOnDemandRequest:{requestMetadata:{requestId},historySyncConfig:{fullSyncDaysLimit:90,storageQuotaMb:64}}
            });
        }catch{requestPending=false;clearTimeout(responseTimer);if(!stopped && socket===current)emit('private-sync',{result:'error'});}
    }
    const create=(privateMode || groupChat)?makeWASocket:makeSocket;
    const current=create({...DEFAULT_CONNECTION_CONFIG,auth:auth.state,
        browser:Browsers.windows('Desktop'),logger:pino({level:'silent'}),
        fireInitQueries:false,markOnlineOnConnect:false,syncFullHistory:canSync(),
        shouldSyncHistoryMessage:msg=>(canSync() && (directoryType(msg.syncType) || currentRequest(msg))) || Array.from(chats.values()).some(c=>c.allowHistory(msg,proto.HistorySync.HistorySyncType.ON_DEMAND)),
        shouldIgnoreJid:jid=>!privateMode?!watchSelection.has(jid):!(privateMode && discover && /^\d+(?::\d+)?@(s\.whatsapp\.net|lid)$/.test(jid)) && !Array.from(chats.values()).some(c=>!c.ignore(jid,auth.state.creds.me)),connectTimeoutMs:25000});
    if(inbox){
        for(const event of ['chats.update','chats.upsert'])current.ev.on(event,rows=>{
            if(transportLive())for(const row of rows)archive.observe(row);
        });
        current.ev.on('messaging-history.set',batch=>{
            if(!transportLive())return;
            for(const pair of batch.lidPnMappings??[])archive.link(pair.lid,pair.pn);
            for(const row of batch.chats??[])archive.observe(row,true);
        });
    }
    function add(scope){
        if(chats.has(scope.phone))return;
        const chat=privateChannel(scope.phone,scope.anchor,emit,()=>!stopped && socket===current,()=>!canSync(),(jid,alt,at)=>archive.permits(jid,alt,at));
        chats.set(scope.phone,chat);chat.attach(current);
        if(online)void chat.open();
    }
    if(privateMode){
        const media=mediaInbox(emit,downloadContentFromMessage,()=>mediaEnabled && transportLive(),(row)=>archive.permits(row.phone.slice(1)+'@s.whatsapp.net',null,row.at));
        for(const scope of scopes)add(scope);
        current.ev.on('messages.upsert',async ({messages,type})=>{
            const received=type==='notify' || type==='append';
            if(stopped || socket!==current)return;
            for(const item of messages){
                const response=item.key?.fromMe && item.message?.protocolMessage?.peerDataOperationRequestResponseMessage;
                for(const result of response?.peerDataOperationResult??[]){
                    const reply=result.fullHistorySyncOnDemandRequestResponse;
                    if(canSync() && requestId && reply?.requestMetadata?.requestId===requestId){
                        if(reply.responseCode!==0){requestPending=false;clearTimeout(responseTimer);}
                        emit('private-sync',{result:({0:'accepted',1:'expired',2:'declined',4:'unsupported',5:'phone-offline'})[reply.responseCode]??'error'});
                    }
                }
                const address=item.key?.remoteJid??'';
                if(!/^\d+(?::\d+)?@(s\.whatsapp\.net|lid)$/.test(address))continue;
                let pn=address;
                if(address.endsWith('@lid')){
                    pn=item.key.remoteJidAlt??'';
                    if(!pn && (discover || chats.size)){
                        try{pn=await current.signalRepository.lidMapping.getPNForLID(address)??'';}catch{pn='';}
                    }
                }
                if(!pn && address.endsWith('@lid')){
                    const registered=[...chats].find(([,chat])=>chat.matches(address));
                    if(registered)pn=registered[0].slice(1)+'@s.whatsapp.net';
                }
                if(!await allowed(address,pn,item.messageTimestamp))continue;
                const number=/^([1-9]\d{6,14})(?::\d+)?@s\.whatsapp\.net$/.exec(pn);
                if(!archive.permits(address,pn,item.messageTimestamp))continue;
                if(number){
                    const phone='+'+number[1];
                    if(mediaEnabled && (discover || chats.has(phone)))media.offer(item,phone,received);
                    if(discover && !chats.has(phone) && privateText(item,number[1]+'@s.whatsapp.net',address.endsWith('@lid')?address:''))add({phone});
                    const chat=chats.get(phone);
                    if(chat)chat.messages([item],address.endsWith('@lid')?address:'',received);
                }
            }
        });
        current.ev.on('messaging-history.set',async batch=>{
            if(!archive.ready)await (archiveWork??firstArchiveAttempt);
            if(!transportLive() || !archive.ready)return;
            for(const c of chats.values())c.historyBatch(batch);
            if(!canSync())return;
            const active=()=>canSync() && !stopped && socket===current;
            historyWork=historyWork.then(async ()=>{
                if(!active())return;
                await directHistory(batch,jid=>current.signalRepository.lidMapping.getPNForLID(jid),
                    data=>{if(active())emit('private-batch',data);},active,allowed,archive.permits);
                if(active()){
                    if((batch.chats?.length || batch.messages?.length) && (directoryType(batch.syncType) || currentRequest(batch)))lastHistoryReceived=Date.now();
                    requestPending=false;clearTimeout(responseTimer);emit('private-sync',{result:'received'});
                }
            }).catch(()=>{if(active())emit('private-sync',{result:'error'});});
        });
        const observeChats=chats=>{
            if(canSync() && !stopped && socket===current)
                historyWork=historyWork.then(()=>directHistory({chats},jid=>current.signalRepository.lidMapping.getPNForLID(jid),
                    data=>emit('private-batch',data),()=>canSync() && !stopped && socket===current,allowed,archive.permits))
                    .catch(()=>{if(socket===current)emit('private-sync',{result:'error'});});
        };
        current.ev.on('chats.upsert',observeChats);
        current.ev.on('chats.update',observeChats);
        control=async cmd=>{
            if(['portrait','media-send','send','history','read'].includes(cmd.action) &&
                !await allowed(String(cmd.phone??'').slice(1)+'@s.whatsapp.net'))throw Error('conversation archived or unverified');
            if(cmd.action==='portrait'){
                const {id,phone}=cmd;
                let data='';
                try{
                    if(!online || !chats.has(phone) || !/^\+[1-9]\d{5,14}$/.test(phone))throw Error();
                    const raw=await current.profilePictureUrl(phone.slice(1)+'@s.whatsapp.net','image',10000);
                    if(raw){
                        const url=new URL(raw);
                        if(url.protocol!=='https:' || !/\.(?:whatsapp\.net|fbcdn\.net|whatsapp\.com)$/.test(url.hostname))throw Error();
                        const response=await fetch(url,{redirect:'error',signal:AbortSignal.timeout(10000)});
                        if(!response.ok || !response.body)throw Error();
                        const chunks=[];
                        let size=0;
                        for await(const chunk of response.body){
                            size+=chunk.length;
                            if(size>4*1024*1024)throw Error();
                            chunks.push(chunk);
                        }
                        data=Buffer.concat(chunks).toString('base64');
                    }
                }catch{ /* A hidden or unavailable image leaves the CRM portrait untouched. */ }
                if(transportLive())emit('private-portrait',{id,phone,data:archive.permits(phone.slice(1)+'@s.whatsapp.net')?data:''});
                return;
            }
            if(cmd.action==='media-setting'){mediaEnabled=cmd.enabled===true;if(!mediaEnabled)media.clear();return;}
            if(cmd.action==='media-fetch'){await media.take(cmd.token,cmd.allow===true);return;}
            if((cmd.action==='send' || cmd.action==='media-send') && cmd.connectionId!==connectionId)
                throw Error('send belongs to a previous connection');
            if(cmd.action==='media-send'){
                if(!online || !chats.has(cmd.phone))throw Error('unknown conversation');
                cmd.dispatched=true;
                const at=await sendMedia(current,cmd);
                if(socket===current && !stopped)emit('private-uploaded',{id:cmd.id,at});
                return;
            }
            if(cmd.action==='sync-settings'){
                discover=cmd.discover===true;
                accountHistory=cmd.directory===true;
                if(canSync())await requestDirectory(cmd.automatic===true);
                else{clearTimeout(responseTimer);clearTimeout(bootstrapTimer);bootstrapTimer=undefined;requestPending=false;requestId='';recentRequest=0;}
                return;
            }
            if(cmd.action==='add'){add(cmd);if(!scopes.some(s=>s.phone===cmd.phone))scopes.push({phone:cmd.phone,anchor:cmd.anchor});return;}
            const chat=chats.get(cmd.phone);
            if(!chat)throw Error('unknown conversation');
            await chat.command(cmd);
        };
    }
    socket=current;
    let syncing=false,refreshQueued=false,directoryTimer,joined=new Set(),pumping=false;
    const slots=new Map(),early=[];
    let haveDirectory=false;

    const live=()=>!stopped && socket===current;
    function reconcile(){
        for(const [jid,slot] of slots){
            if(!joined.has(jid) || watchSelection.get(jid)!==slot.token)slots.delete(jid);
        }
        for(const [jid,token] of watchSelection){
            if(joined.has(jid) && !slots.has(jid))slots.set(jid,{token,state:'waiting'});
            else if(haveDirectory && !joined.has(jid))emit('member-unavailable',{jid,token});
        }
        void pump();
    }
    async function pump(){
        if(pumping || !online)return;
        pumping=true;
        try{
            while(live()){
                const next=[...slots].find(([,s])=>s.state==='waiting');
                if(!next)break;
                const [jid,slot]=next;slot.state='loading';
                try{
                    const roster=await readRoster(current.query,jid);
                    if(live() && slots.get(jid)===slot){
                        emit('roster',{...roster,token:slot.token});slot.state=roster.complete?'ready':'partial';
                    }
                }catch{
                    if(live() && slots.get(jid)===slot){
                        slot.state='error';emit('member-error',{jid,token:slot.token});
                    }
                }
            }
        }finally{pumping=false;}
    }
    async function syncGroups(refresh=false){
        if(privateMode || !online || !(targetTitle || allGroups))return;
        if(syncing){refreshQueued ||= refresh;return;}
        syncing=true;
        try{
            const outcome=allGroups?await joinedDirectory(current.query):await findTargetGroup(current.query,targetTitle,pinnedGroup);
            if(!live())return;
            if(!allGroups && outcome.result==='match')pinnedGroup=outcome.jid;
            emit('directory',outcome);
            if(outcome.result==='catalog' || outcome.result==='match' || outcome.result==='missing'){
                haveDirectory=true;
                joined=new Set(outcome.result==='catalog'?outcome.groups.map(g=>g.id):outcome.result==='match'?[outcome.jid]:[]);
                for(const slot of slots.values())if(slot.state==='error' || slot.state==='partial' || (refresh && slot.state==='ready'))slot.state='waiting';
                reconcile();
                for(const {event,token} of early.splice(0)){
                    if(slots.get(event.jid)?.token===token)emit('member-event',{...event,token});
                }
            }
        }catch{if(live())emit('directory',{result:'query-error'});}
        finally{
            syncing=false;
            if(refreshQueued && live()){refreshQueued=false;void syncGroups(true);}
        }
    }
    if(!privateMode && !groupChat)current.ev.on('messages.upsert',({messages,type})=>{
        if(!live() || type!=='notify')return;
        for(const item of messages){
            const jid=item.key?.remoteJid,token=watchSelection.get(jid);
            if(!token || (haveDirectory && !joined.has(jid)))continue;
            const speech=liveGroupSpeech(item,type);
            if(speech)emit('group-speech',{...speech,token});
        }
    });
    if(groupChat)current.ev.on('messages.upsert',async ({messages,type})=>{
        const received=type==='notify' || type==='append';
        if(!live())return;
        for(const item of messages){
            const {remoteJid:jid,id,participant,fromMe}=item.key??{};
            const token=watchSelection.get(jid);
            if(!token || !await allowed(jid,null,item.messageTimestamp) || watchSelection.get(jid)!==token || (haveDirectory && !joined.has(jid)))continue;
            const message=item.message?.ephemeralMessage?.message??item.message;
            const body=message?.conversation??message?.extendedTextMessage?.text;
            const author=fromMe?'我':participant;
            const at=Number(item.messageTimestamp);
            if(id && author && typeof body==='string' && body.trim() && body.length<=65536 && Number.isSafeInteger(at))
                emit('group-text',{jid,token,id,author,body,at,outgoing:!!fromMe,notify:received});
        }
    });
    if(!privateMode)control=async cmd=>{
        if(cmd.action==='group-send'){
            const {jid,id,token,text}=cmd;
            if(!groupChat || cmd.connectionId!==connectionId || !live() || !online || !joined.has(jid) || !token || watchSelection.get(jid)!==token ||
                !/^[A-F0-9]{32}$/.test(id) || typeof text!=='string' || !text.trim() || text.length>16000)throw Error('invalid group send');
            if(!await allowed(jid))throw Error('group archived or unverified');
            cmd.dispatched=true;
            const sent=await current.sendMessage(jid,{text},{messageId:id});
            if(!live() || !archive.permits(jid,null,sent?.messageTimestamp) || sent?.key?.id!==id || sent.key.remoteJid!==jid || sent.key.fromMe!==true)throw Error('unconfirmed group send');
            emit('group-text',{jid,token,id,author:'我',body:text,at:Number(sent.messageTimestamp),outgoing:true});
            return;
        }
        if(cmd.action==='groups-refresh')await syncGroups(true);
        if(cmd.action==='watch-groups'){watchSelection=readSelection(cmd.groups);reconcile();}
    };
    const onNotice=node=>{
        const jid=node.attrs?.from,token=watchSelection.get(jid);
        if(!token || !live() || (haveDirectory && !slots.has(jid)))return;
        try{
            for(const event of membershipNotice(node,jid)){
                if(haveDirectory)emit('member-event',{...event,token});
                else if(early.length<8192)early.push({event,token});
                else throw Error('notification buffer full');
            }
        }catch{if(online)emit('member-error',{jid,token});}
    };
    if(!privateMode)current.ws.on('CB:notification,type:w:gp2',onNotice);
    current.ev.on('creds.update',data=>{if(live())auth.save(data);});
    current.ev.on('connection.update',async update=>{
        if(stopped || socket!==current)return;
        if(update.isNewLogin){++revision;emit('paired');}
        if(update.qr && !update.isNewLogin){
            const id=++revision;
            const image=await QRCode.toBuffer(update.qr,{width:320,margin:4,errorCorrectionLevel:'M'});
            if(!stopped && socket===current && id===revision)emit('qr',{image:image.toString('base64')});
        }
        if(update.connection==='open'){
            if(online)return;
            ++revision; retries=0; emit('online',{connectionId});
            online=true;
            if(inbox){await syncArchive();if(!transportLive() || !online)return;}
            for(const chat of chats.values())void chat.open();
            if(!privateMode && (targetTitle || allGroups)){void syncGroups();directoryTimer=setInterval(()=>void syncGroups(true),300000);directoryTimer.unref();}
        }
        if(update.connection==='close'){
            finishArchiveAttempt();
            if(!privateMode) current.ws.off('CB:notification,type:w:gp2',onNotice);
            clearInterval(directoryTimer);clearTimeout(bootstrapTimer);clearTimeout(responseTimer);clearTimeout(archiveRetry);archive.flush();online=false;for(const chat of chats.values())chat.close();control=undefined;++revision;socket=undefined;
            const code=update.lastDisconnect?.error?.output?.statusCode;
            if(code===DisconnectReason.loggedOut){auth.revoke();fail('revoked');return;}
            if(code===DisconnectReason.connectionReplaced){fail('replaced');return;}
            if([DisconnectReason.badSession,DisconnectReason.multideviceMismatch,DisconnectReason.forbidden].includes(code) && code!=null){fail('session-error');return;}
            // Linked accounts outlive the window and transient network outages.
            if(!auth.state.creds.me?.id && !auth.state.creds.registered && retries>=3){fail('offline');return;}
            retries=Math.min(retries+1,7);
            emit('reconnecting');
            timer=setTimeout(connect,code===DisconnectReason.restartRequired?200:Math.min(60000,1000*2**(retries-1))+Math.floor(Math.random()*500));
        }
    });
}
function readSelection(rows=[]){
    if(!Array.isArray(rows) || rows.length>5000)throw Error('invalid watch list');
    const map=new Map();
    for(const {jid,token} of rows){
        if(typeof jid!=='string' || !/^[0-9]{5,20}(?:-[0-9]{5,20})?@g\.us$/.test(jid) || typeof token!=='string' || !/^[0-9a-f]{32}$/.test(token))throw Error('invalid watch');
        map.set(jid,token);
    }
    return map;
}
input.once('line',line=>{
    try{
        const {key,target,watchGroups,privateAccounts}=JSON.parse(line);
        watchSelection=readSelection(watchGroups);
        privateMode=Array.isArray(privateAccounts);
        groupChat=JSON.parse(line).groupChat===true;
        if(groupChat && (privateMode || JSON.parse(line).allGroups!==true))throw Error("invalid group scope");
        allGroups=JSON.parse(line).allGroups===true;pinnedGroup=JSON.parse(line).pinnedGroup??'';
        if(allGroups && (target || pinnedGroup))throw Error('mixed directory modes');
        if(privateMode && (target || watchSelection.size || allGroups || pinnedGroup))throw Error('mixed scope');
        scopes=privateAccounts??[];
        mediaEnabled=privateMode && JSON.parse(line).mediaEnabled===true;
        discover=privateMode && JSON.parse(line).discover===true;
        accountHistory=privateMode && JSON.parse(line).accountHistory===true;
        input.on('line',async raw=>{
            let id,cmd;
            try{
                cmd=JSON.parse(raw);id=cmd.id;
                if(!control)throw Error('offline');
                await control(cmd);
            }catch{
                // dispatched=false proves the message never left this process, so the client may offer a safe resend.
                const dispatched=cmd?.dispatched===true;
                if(groupChat && id)emit('group-send-error',{id,dispatched});else if(privateMode)emit('private-command-error',{id,dispatched});else emit('directory',{result:'query-error'});
            }
        });
        if(target!=null && (typeof target!=='string' || !target.trim() || target.length>180))throw new Error('invalid scope');
        targetTitle=target;
        auth=openAuth(process.cwd(),Buffer.from(key,'base64'));
    }
    catch{fail('store-error');return;}
    emit('connecting');
    connect();
});
