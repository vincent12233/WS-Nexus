import assert from 'node:assert/strict';
import {randomBytes} from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {pathToFileURL} from 'node:url';

const {openAuth}=await import(pathToFileURL(path.resolve(process.argv[2],'auth.mjs')));
const dir=fs.mkdtempSync(path.join(os.tmpdir(),'WSNexus-SyntheticAuth-'));
try{
    const key=randomBytes(32);
    let auth=openAuth(dir,key);
    const marker='synthetic-session-marker';
    auth.save({me:{id:marker}});
    await auth.state.keys.set({'pre-key':{'7':{private:Buffer.from(marker)}}});
    const persisted=fs.readFileSync(path.join(dir,'device.sealed'));
    assert.ok(!persisted.includes(Buffer.from(marker)));
    auth=openAuth(dir,key);
    assert.equal(auth.state.creds.me.id,marker);
    assert.equal((await auth.state.keys.get('pre-key',['7']))['7'].private.toString(),marker);
    assert.throws(()=>openAuth(dir,randomBytes(32)));
    await auth.state.keys.set({'pre-key':{'7':null}});
    assert.equal((await openAuth(dir,key).state.keys.get('pre-key',['7']))['7'],undefined);
    auth.revoke();
    assert.equal(openAuth(dir,key).state.creds.me,undefined);
    console.log('PASS encrypted persistence, reconnect state, key deletion, wrong-key rejection and revocation');
}finally{
    for(const name of fs.readdirSync(dir))fs.unlinkSync(path.join(dir,name));
    fs.rmdirSync(dir);
}
