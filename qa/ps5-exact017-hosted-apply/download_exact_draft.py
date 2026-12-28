import os,sys,json,urllib.request,urllib.parse,hashlib,pathlib,re
R='loudply0-eng/PS5-Windows-Hub-Builder'
NAME='ps5-exact017-original-updater-qa-v1.aesgcm'
TAG='ps5-exact017-original-updater-qa-20261228-v2'
PINS=[85097689,379,96,161735760,66235040,525,97]
MAGIC=b'PS5QA017-AESGCM-v1\n'
SIZE=len(MAGIC)+sum(x+28 for x in PINS)
def req(x):
 if not x: raise SystemExit('DRAFT_TRANSFER_GATE_REFUSED')
rid,aid,sha,out=sys.argv[1:]; req(re.fullmatch('[0-9]{1,20}',rid) and re.fullmatch('[0-9]{1,20}',aid) and re.fullmatch('[0-9a-f]{64}',sha))
token=os.environ.pop('QA_GH_TOKEN','');req(bool(token)); root='https://api.github.com/repos/'+R
class StrictRedirect(urllib.request.HTTPRedirectHandler):
 def redirect_request(self,req_,fp,code,msg,headers,newurl):
  a=urllib.parse.urlsplit(newurl)
  req(a.scheme=='https' and a.hostname in {'release-assets.githubusercontent.com','objects.githubusercontent.com'} and not a.username and not a.password and a.port in (None,443))
  return urllib.request.Request(newurl,headers={'Accept':'application/octet-stream'},method='GET')
opener=urllib.request.build_opener(StrictRedirect())
def request(url,accept):
 req(url.startswith(root+'/'))
 return opener.open(urllib.request.Request(url,headers={'Authorization':'Bearer '+token,'Accept':accept,'User-Agent':'PS5-exact017-qa','X-GitHub-Api-Version':'2022-11-28'}),timeout=120)
try:
 with request(root+'/releases/'+rid,'application/vnd.github+json') as r:
  req(r.status==200 and r.geturl()==root+'/releases/'+rid)
  b=r.read(65537); req(len(b)<=65536); d=json.loads(b)
 req(d['id']==int(rid) and d['draft'] is True and d['prerelease'] is False and d['tag_name']==TAG and d['author']['id']==277810005 and len(d['assets'])==1)
 a=d['assets'][0]
 req(a['id']==int(aid) and a['name']==NAME and a['state']=='uploaded' and a['size']==SIZE and a['digest']=='sha256:'+sha and a['uploader']['id']==277810005)
 p=pathlib.Path(out);req(not p.exists() and not p.is_symlink())
 h=hashlib.sha256();n=0
 with request(root+'/releases/assets/'+aid,'application/octet-stream') as r, p.open('xb') as f:
  req(r.status==200)
  while True:
   v=r.read(1024*1024)
   if not v:break
   n+=len(v);req(n<=SIZE);h.update(v);f.write(v)
 req(n==SIZE and h.hexdigest()==sha)
 print('EXACT_DRAFT_CIPHERTEXT_READ_ONLY_PIN_VERIFIED')
except Exception:
 raise SystemExit('EXACT_DRAFT_CIPHERTEXT_READ_FAILED_NO_SECRET_OR_APP_RUN')