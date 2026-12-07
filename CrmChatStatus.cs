using System;
using Microsoft.Data.Sqlite;

namespace WSNexus;

// Per-message delivery state. WhatsApp shows a clock while the text is on its way, one tick when the
// server accepted it, two when the recipient's phone has it, and blue ticks once it was read.
internal static class ChatStatus
{
    internal const string Sending="sending";
    internal const string Sent="sent";
    internal const string Delivered="delivered";
    internal const string Read="read";
    internal const string Failed="failed";
    // Rows written before per-message status existed carry no value and count as accepted by the device.
    internal static int Rank(string status)=>status switch{Sending=>1,Sent=>2,Delivered=>3,Read=>4,Failed=>0,_=>2};
    internal static bool IsOutgoingState(string status)=>status is Sending or Sent or Delivered or Read or Failed;
}

internal sealed partial class CrmStore
{
    private const string MessageStatusSchema="""
        ALTER TABLE message ADD COLUMN status TEXT NOT NULL DEFAULT '';
        ALTER TABLE message ADD COLUMN provider_key TEXT NOT NULL DEFAULT '';
        CREATE INDEX message_provider ON message(account,provider_key);
        PRAGMA user_version=30;
        """;

    // The bubble must exist before the network call, so a slow or refused send never looks like nothing happened.
    // A retry of the same text reuses the failed bubble instead of stacking a second copy in the timeline.
    internal void BeginOutgoingText(string account,string phone,string key,string body)
    {
        Write(db=>{
            RequireRole(db,account,"普通 WS");
            CheckPrivatePeer(db,account,phone);
            var reuse=Scalar(db,"""
                SELECT id FROM message WHERE account=$p0 AND phone=$p1 AND direction='发件'
                AND body=$p2 AND status=$p3 AND source_id<>$p4 ORDER BY id DESC LIMIT 1
                """,account,phone,body,ChatStatus.Failed,"WS-CHAT/"+key);
            if(reuse!=null){
                Run(db,"UPDATE message SET source_id=$p0,status=$p1,provider_key=$p2,at=$p3 WHERE id=$p4",
                    "WS-CHAT/"+key,ChatStatus.Sending,key,DateTimeOffset.UtcNow.ToString("O"),reuse);
                return;
            }
            Run(db,"""
                INSERT INTO message(account,source_id,phone,body,at,direction,status,provider_key)
                VALUES($p0,$p1,$p2,$p3,$p4,'发件',$p5,$p6)
                ON CONFLICT(account,phone,source_id) DO UPDATE SET
                    status=CASE WHEN message.status IN('','failed') THEN $p5 ELSE message.status END
                """,account,"WS-CHAT/"+key,phone,body,DateTimeOffset.UtcNow.ToString("O"),ChatStatus.Sending,key);
        });
    }

    // Delivery states only move forward: a late "sent" never erases a blue tick, and a failed retry
    // starts from "sending" again.
    internal bool AdvanceMessageStatus(string account,string phone,string key,string status)
    {
        bool changed=false;
        Write(db=>{
            var current=Scalar(db,"""
                SELECT status FROM message WHERE account=$p0 AND phone=$p1
                AND source_id IN($p2,$p3) ORDER BY id LIMIT 1
                """,account,phone,"WS-CHAT/"+key,"WS-MEDIA/"+key) as string;
            if(current==null)return;
            if(status!=ChatStatus.Failed && ChatStatus.Rank(status)<=ChatStatus.Rank(current))return;
            changed=Run(db,"""
                UPDATE message SET status=$p0 WHERE account=$p1 AND phone=$p2
                AND source_id IN($p3,$p4)
                """,status,account,phone,"WS-CHAT/"+key,"WS-MEDIA/"+key)>0;
        });
        return changed;
    }

    // A body the transport refuses before it is sent (for example a blocked language) leaves no bubble.
    internal void DiscardOutgoingText(string account,string phone,string key)=>Write(db=>
        Run(db,"DELETE FROM message WHERE account=$p0 AND phone=$p1 AND source_id=$p2 AND direction='发件' AND status=$p3",
            account,phone,"WS-CHAT/"+key,ChatStatus.Sending));

    // Applied only when the peer's read receipt arrives (or the local demo channel simulates one).
    internal void MarkOutgoingRead(string account,string phone)=>Write(db=>
        Run(db,"""
            UPDATE message SET status=$p0 WHERE account=$p1 AND phone=$p2 AND direction='发件'
            AND status IN($p3,$p4,$p5,$p6)
            """,ChatStatus.Read,account,phone,ChatStatus.Sending,ChatStatus.Sent,ChatStatus.Delivered,""));
}
