# Faux serveur Fapshi (sandbox) pour tester le parcours de paiement sans identifiants réels.
import json, uuid, sys
from http.server import BaseHTTPRequestHandler, HTTPServer
TX={}; CALLS=[]
USER,KEY='mock-user','FAK_TEST_mockkey'
class H(BaseHTTPRequestHandler):
    def log_message(self,*a): pass
    def send(self,code,obj):
        b=json.dumps(obj).encode(); self.send_response(code); self.send_header('Content-Type','application/json'); self.send_header('Content-Length',str(len(b))); self.end_headers(); self.wfile.write(b)
    def body(self):
        if 'chunked' in (self.headers.get('Transfer-Encoding') or ''):
            data=b''
            while True:
                n=int(self.rfile.readline().strip() or b'0',16)
                if n==0: self.rfile.readline(); break
                data+=self.rfile.read(n); self.rfile.readline()
            return json.loads(data or b'{}')
        n=int(self.headers.get('Content-Length') or 0); return json.loads(self.rfile.read(n) or b'{}')
    def authed(self): return self.headers.get('apiuser')==USER and self.headers.get('apikey')==KEY
    def do_POST(self):
        if self.path=='/initiate-pay':
            if not self.authed(): return self.send(401,{'message':'Invalid credentials'})
            b=self.body(); CALLS.append(b)
            a=b.get('amount')
            if not isinstance(a,int) or a<100: return self.send(400,{'message':'amount cannot be less than 100 XAF'})
            tid='MOCK'+uuid.uuid4().hex[:10]
            TX[tid]={'transId':tid,'status':'CREATED','amount':a,'externalId':b.get('externalId'),'userId':b.get('userId'),'medium':None,'financialTransId':None,'email':b.get('email'),'redirectUrl':b.get('redirectUrl')}
            return self.send(200,{'message':'Payment initiated','link':f'https://checkout.fapshi.mock/{tid}','transId':tid,'dateInitiated':'2026-12-23'})
        if self.path.startswith('/_set/'):   # contrôle du test : /_set/<transId>
            tid=self.path.split('/')[2]; TX[tid].update(self.body()); return self.send(200,TX[tid])
        self.send(404,{})
    def do_GET(self):
        if self.path.startswith('/payment-status/'):
            if not self.authed(): return self.send(401,{'message':'Invalid credentials'})
            tid=self.path.split('/')[2]
            return self.send(200,TX[tid]) if tid in TX else self.send(404,{'message':'Transaction not found'})
        if self.path=='/_calls': return self.send(200,CALLS)
        if self.path=='/_tx': return self.send(200,TX)
        self.send(404,{})
HTTPServer(('localhost',int(sys.argv[1]) if len(sys.argv)>1 else 5099),H).serve_forever()
