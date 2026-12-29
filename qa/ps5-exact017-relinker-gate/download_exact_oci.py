import os,sys,pathlib,re,hashlib,urllib.request,urllib.parse
HOST='objectstorage.eu-frankfurt-1.oraclecloud.com'
NS='frjtw9k8dxhn';BUCKET='ps5hub-release-qa-private'
SIZE=318787226
def req(ok):
 if not ok:raise ValueError('EXACT_OCI_GATE')
class NoRedirect(urllib.request.HTTPRedirectHandler):
 def redirect_request(self,*args,**kwargs):return None
try:
 obj,sha,out=sys.argv[1:]
 req(re.fullmatch(r'ps5-windows/qa-hosted-apply/20261229-[0-9a-f]{32}/cipher-[0-9a-f]{64}\.aesgcm',obj))
 req(re.fullmatch('[0-9a-f]{64}',sha) and obj.endswith('cipher-'+sha+'.aesgcm'))
 url=os.environ.pop('QA_OCI_PAR_URL','');u=urllib.parse.urlsplit(url)
 req(u.scheme=='https' and u.hostname==HOST and u.port in (None,443) and not u.username and not u.password and not u.query and not u.fragment)
 path=urllib.parse.unquote(u.path);prefix='/p/';rest='/n/'+NS+'/b/'+BUCKET+'/o/'+obj
 req(path.startswith(prefix) and path.endswith(rest))
 token=path[len(prefix):-len(rest)];req(16<=len(token)<=1024 and '/' not in token)
 p=pathlib.Path(out);req(not p.exists() and not p.is_symlink())
 h=hashlib.sha256();n=0
 opener=urllib.request.build_opener(NoRedirect())
 with opener.open(urllib.request.Request(url,method='GET',headers={'Accept-Encoding':'identity','User-Agent':'PS5-exact017-qa'}),timeout=120) as r,p.open('xb') as f:
  req(r.status==200 and r.geturl()==url and r.headers.get('Content-Length')==str(SIZE))
  while True:
   b=r.read(1048576)
   if not b:break
   n+=len(b);req(n<=SIZE);h.update(b);f.write(b)
 req(n==SIZE and h.hexdigest()==sha)
 print('EXACT_OCI_PRIVATE_CIPHERTEXT_READ_PIN_VERIFIED')
except Exception:
 raise SystemExit('EXACT_OCI_PRIVATE_READ_FAILED_NO_DECRYPT_NO_APP_RUN')
