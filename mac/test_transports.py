import base64
from datetime import datetime, timezone
import errno
import hmac
import ipaddress
import json
import os
from pathlib import Path
import socket
import stat
import tempfile
import time
import unittest
from unittest.mock import patch

from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
from qibai_bridge import APPROVAL, CompletionRelay, Enrollment, FastLan, PAIR, derive, iso, physical_lans, write_json

THREAD = "aaaaaaaa-aaaa-4aaa-aaaa-aaaaaaaaaaaa"


def enc(key,iv,plain):
    n = 16-len(plain)%16
    aes = Cipher(algorithms.AES(key),modes.CBC(iv)).encryptor()
    return aes.update(plain+bytes([n])*n)+aes.finalize()


def dec_label(key,label,packet):
    secret = hmac.digest(key,label.encode("ascii"),"sha256")
    blob = base64.b64decode(packet,validate=True)
    decrypt = Cipher(algorithms.AES(secret),modes.CBC(blob[:16])).decryptor()
    plain = decrypt.update(blob[16:])+decrypt.finalize()
    n = plain[-1]
    assert 1<=n<=16 and plain[-n:]==bytes([n])*n
    return json.loads(plain[:-n])


class Channels(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.drive = Path(temp.name)/"private"
        self.root = Path(temp.name)/"local"
        self.store = self.root/"channels"/THREAD
        self.key = bytes(range(32))
        self.now = datetime.now(timezone.utc)
        self.old = {"turnId":"11111111-1111-4111-a111-111111111111","at":iso(self.now)}
        self.new = {"turnId":"22222222-2222-4222-a222-222222222222","at":iso(self.now)}
        self.feed = dict(schema=1,threadId=THREAD,observedAt=iso(self.now),turnId=self.new["turnId"],
                         state="completed",summary="本轮任务已完成",completedAt=iso(self.now),
                         completions=[self.old,self.new])
        write_json(self.drive/PAIR,{"schema":1,"key":base64.b64encode(self.key).decode()})

    def deny(self,paths,code=errno.EPERM):
        original = Path.open
        def check(path,*args,**kwargs):
            if path in paths:
                raise PermissionError(code,"File Provider rejected this open")
            return original(path,*args,**kwargs)
        return patch.object(Path,"open",check)

    def test_interactive_enrollment_lan_independent_and_exact_provider_error(self):
        file = Enrollment(self.drive,self.store)
        denied = [self.drive/PAIR,self.drive/APPROVAL]
        with self.deny(denied):
            self.assertEqual(file.current(),(None,False))
        self.assertEqual(file.resolve("install"),(self.key,False))
        with self.deny(denied):
            self.assertEqual(file.current(),(self.key,False))
        write_json(self.drive/APPROVAL,dict(schema=1,provider="ntfy.sh",enabled=True))
        self.assertEqual(file.resolve("import"),(self.key,True))
        self.assertEqual(list(file.folder.iterdir()),[file.file])
        if os.name=="posix":
            self.assertEqual(stat.S_IMODE(file.folder.stat().st_mode),0o700)
            self.assertEqual(stat.S_IMODE(file.file.stat().st_mode),0o600)
        with self.deny(denied,errno.EACCES):
            self.assertEqual(file.current(),(None,False))
        with self.deny(denied):
            self.assertEqual(Enrollment(self.drive,self.store).current(),(self.key,True))
        write_json(self.drive/APPROVAL,dict(schema=1,provider="other",enabled=True))
        self.assertEqual(file.current(),(self.key,False))
        with self.deny(denied):
            self.assertEqual(file.current(),(self.key,False))

    def test_pair_rotation_removal_and_shared_relay_revocation_survive_denials(self):
        file = Enrollment(self.drive,self.store)
        both = [self.drive/PAIR,self.drive/APPROVAL]
        write_json(self.drive/APPROVAL,dict(schema=1,provider="ntfy.sh",enabled=True))
        self.assertEqual(file.resolve("import"),(self.key,True))
        write_json(self.drive/APPROVAL,dict(schema=1,provider="ntfy.sh",enabled=False))
        self.assertEqual(file.current(),(self.key,False))
        with self.deny(both):
            self.assertEqual(file.current(),(self.key,False))
        write_json(self.drive/APPROVAL,dict(schema=1,provider="ntfy.sh",enabled=True))
        self.assertEqual(file.current(),(self.key,True))
        key2 = bytes(range(31,-1,-1))
        write_json(self.drive/PAIR,dict(schema=1,key=base64.b64encode(key2).decode()))
        with self.deny([self.drive/APPROVAL]):
            self.assertEqual(file.current(),(key2,False))
        with self.deny(both):
            self.assertEqual(file.current(),(key2,False))
        self.assertEqual(file.current(),(key2,True))
        (self.drive/APPROVAL).unlink()
        self.assertEqual(file.current(),(key2,False))
        with self.deny(both):
            self.assertEqual(file.current(),(key2,False))
        (self.drive/PAIR).unlink()
        self.assertEqual(file.current(),(None,False))
        with self.deny(both):
            self.assertEqual(file.current(),(None,False))

    def test_local_disable_stops_queued_send_persists_across_install_and_restart(self):
        from qibai_bridge import main
        file = Enrollment(self.drive,self.store)
        write_json(self.drive/APPROVAL,dict(schema=1,enabled=True,provider="ntfy.sh"))
        self.assertEqual(file.resolve("import"),(self.key,True))
        calls=[]
        relay=CompletionRelay(self.drive,self.store,THREAD,enc,lambda *args:calls.append(args))
        with self.deny([self.drive/PAIR,self.drive/APPROVAL]):
            relay.update(dict(threadId=THREAD,completions=[self.old]));relay.configure();relay.flush(self.now,0)
            relay.update(self.feed)
            with patch("sys.argv",["bridge","--local-store",str(self.root),"--thread-id",THREAD,"--disable-relay"]), patch("qibai_bridge.personal_drive",side_effect=AssertionError):
                main()
            relay.flush(self.now,1)
            self.assertFalse(calls)
            self.assertEqual(Enrollment(self.drive,self.store).current(),(self.key,False))
            with self.assertRaises(ValueError):
                file.resolve("enable")
        self.assertEqual(file.resolve("install"),(self.key,False))
        self.assertEqual(file.resolve("import"),(self.key,False))
        self.assertEqual(file.resolve("enable"),(self.key,True))

    def test_loopback_encrypted_and_bound_to_fresh_single_nonce(self):
        link = FastLan(self.drive,self.store,THREAD,None)
        link.aes = enc
        link.set_key(self.key)
        link.update(self.feed)
        expected = ipaddress.ip_network("127.0.0.0/8")
        nonce = "%08x"%int(time.time())+"a"*24
        start = "Q1 "+nonce
        query = (start+" "+base64.b64encode(hmac.digest(self.key,start.encode(),"sha256")).decode()).encode()
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as client, socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as mac:
            mac.bind(("127.0.0.1",0))
            client.settimeout(2);mac.settimeout(2)
            client.sendto(query,mac.getsockname())
            data,addr=mac.recvfrom(128)
            self.assertIsNone(link.reply(data,"10.0.0.4",expected,time.time()))
            self.assertIsNone(link.reply(data[:-1]+b"!",addr[0],expected,time.time()))
            self.assertIsNone(link.reply(data,addr[0],expected,time.time()+100))
            mac.sendto(link.reply(data,addr[0],expected,time.time()),addr)
            response,source = client.recvfrom(4096)
            self.assertEqual(source,mac.getsockname())
            head,tag = response.rsplit(b" ",1)
            self.assertTrue(hmac.compare_digest(base64.b64decode(tag),hmac.digest(self.key,head,"sha256")))
            kind,n,ct = head.split(b" ")
            self.assertEqual((kind,n),(b"R1",nonce.encode()))
            self.assertNotIn(THREAD.encode(),response)
            self.assertEqual(dec_label(self.key,"qibai-fast-aes-v1",ct),self.feed)
            self.assertLess(len(response),1400)
            self.assertIsNone(link.reply(data,addr[0],expected,time.time()))

    def test_mac_advertises_only_local_lans(self):
        sample = ("en0: flags=8863<UP,BROADCAST,RUNNING> mtu 1500\n"
                  "\tinet 192.168.1.30 netmask 0xffffff00 broadcast 192.168.1.255\n\tstatus: active\n"
                  "en1: flags=8863<UP,BROADCAST,RUNNING> mtu 1500\n"
                  "\tinet 8.8.8.8 netmask 0xffffff00 broadcast 8.8.8.255\n"
                  "utun1: flags=8051<UP,POINTOPOINT> mtu 1500\n\tinet 10.9.0.1 netmask 0xffffff00\n")
        self.assertEqual(physical_lans(sample),{"192.168.1.30":ipaddress.ip_network("192.168.1.0/24")})
        descriptors = []
        class Sink:
            def put(self,name,data): descriptors.append(data)
        link = FastLan(self.drive,self.store,THREAD,Sink())
        link.aes = enc
        with patch("qibai_bridge.local_lans",return_value={}):
            link.configure()
        self.assertTrue(descriptors)
        d=descriptors[0];r=d["record"].encode()
        self.assertEqual(base64.b64decode(d["mac"]),hmac.digest(self.key,b"endpoint1\n"+r,"sha256"))
        self.assertEqual(json.loads(base64.b64decode(r))["threadId"],THREAD)

    def test_foreign_channel_cannot_seed_a_transport_or_replay_checkpoint(self):
        outside = self.new["turnId"]
        foreign = dict(self.feed,threadId=outside)
        lan = FastLan(self.drive,self.store,THREAD,None)
        lan.update(foreign)
        self.assertIsNone(lan.snapshot)
        posted = []
        write_json(self.drive/APPROVAL,{"schema":1,"enabled":True,"provider":"ntfy.sh"})
        relay = CompletionRelay(self.drive,self.store,THREAD,enc,lambda *args:posted.append(args))
        relay.configure()
        relay.update(foreign)
        self.assertIsNone(relay.latest)
        relay.update(dict(threadId=THREAD,completions=[self.old]))
        relay.flush(self.now,0)
        checkpoint = json.loads(relay.marker.read_bytes())
        checkpoint.update(threadId=outside,pending=[self.new])
        write_json(relay.marker,checkpoint)
        restarted = CompletionRelay(self.drive,self.store,THREAD,enc,lambda *args:posted.append(args))
        restarted.configure()
        restarted.update(self.feed)
        restarted.flush(self.now,1)
        self.assertFalse(posted)

    def test_relay_opt_in_baseline_and_signed_encrypted_completion_only(self):
        calls=[]
        relay=CompletionRelay(self.drive,self.store,THREAD,enc,lambda u,b:calls.append((u,b)))
        relay.update(dict(threadId=THREAD,completions=[self.old]));relay.configure();relay.flush(self.now,0)
        self.assertFalse(calls)
        write_json(self.drive/relay.settings,{"schema":1,"enabled":True,"provider":"ntfy.sh"})
        relay.configure();relay.flush(self.now,1)
        self.assertFalse(calls)
        relay.update(self.feed);relay.flush(self.now,2);relay.flush(self.now,3)
        self.assertEqual(len(calls),1)
        url,body=calls[0]
        self.assertEqual(url,"https://ntfy.sh/q-"+hmac.digest(self.key,b"qibai-relay-topic-v1","sha256").hex()[:40])
        head,tag=body.rsplit(b" ",1)
        self.assertEqual(base64.b64decode(tag),hmac.digest(derive(self.key,"qibai-relay-auth-v1"),head,"sha256"))
        self.assertEqual(head[:3],b"E1 ")
        self.assertNotIn(THREAD.encode(),body)
        d=dec_label(self.key,"qibai-relay-aes-v1",head[3:])
        self.assertEqual(d["state"],"completed")
        self.assertEqual(d["completions"],[self.new])
        self.assertEqual(d["threadId"],THREAD)
        self.assertEqual(d["turnId"],self.new["turnId"])
        relay=CompletionRelay(self.drive,self.store,THREAD,enc,lambda u,b:calls.append((u,b)))
        relay.configure();relay.update(self.feed);relay.flush(self.now,8)
        self.assertEqual(len(calls),1)


if __name__=="__main__":
    unittest.main()
