"""Performative Mail sound samples, synthesised from scratch (no recordings, no third-party samples).
Usage: python3 sfx.py OUTDIR
Rule: pitched sounds use only D, E, G, A so they fit both the major (day) and minor (raid) music.
The single exception is po_damaged, which uses G#, reserved for the Post Office."""
import sys, wave, numpy as np
from scipy.signal import butter, sosfilt
SR=44100; rng=np.random.default_rng(7); out=sys.argv[1]
N={'D':2,'E':4,'G':7,'G#':8,'A':9}
def hz(n): return 440*2**((N[n[:-1]]-9)/12+int(n[-1])-4)
def T(d): return np.arange(int(d*SR))/SR
def filt(x,lo=None,hi=None):
    if lo: x=sosfilt(butter(2,lo,'hp',fs=SR,output='sos'),x)
    if hi: x=sosfilt(butter(2,hi,'lp',fs=SR,output='sos'),x)
    return x
def noise(d,lo=None,hi=None): return filt(rng.normal(size=int(d*SR)),lo,hi)
def env(n,a,dec): t=np.arange(n)/SR; return np.minimum(1,t/a)*np.exp(-np.maximum(0,t-a)/dec)
def mix(*ps):
    L=max(int(o*SR)+len(x) for o,x,g in ps); y=np.zeros(L)
    for o,x,g in ps: i=int(o*SR); y[i:i+len(x)]+=x*g
    return y
def modes(f,parts,d): t=T(d); return sum(g*np.sin(2*np.pi*f*r*t)*np.exp(-t/k) for r,g,k in parts)
# --- the materials
def paper(d=.12,a=.02,bright=1.):       # flutter: noise broken into tiny crackles
    n=noise(d,1800,9000*bright); cr=np.repeat(rng.random(int(d*260)+1)**2,SR//260+1)[:len(n)]
    return n*cr*env(len(n),a,d/3)*.9
def card(f=150,d=.22):                  # cardboard: short hollow thup
    return modes(f,[(1,1,.05),(1.62,.5,.035),(2.4,.25,.02)],d)+noise(d,300,2200)*env(int(d*SR),.002,.018)*.35
def grab(p=1.):                         # picking up a box: soft hands on cardboard, a short slide, a lighter lift. No ringing partials, they read as metal
    def pat(lo,hi,f0,f1,d):             # muffled pat: dull noise plus one very short low tone that glides up
        t=T(.14); f=f0+(f1-f0)*np.minimum(1,t/.06); body=np.sin(2*np.pi*np.cumsum(f)/SR)*env(len(t),.006,d*.8)
        return filt(rng.normal(size=len(t))*env(len(t),.006,d),lo,hi)*1.6+body*.55
    sl=noise(.12,350,1500)*np.sin(np.pi*np.linspace(0,1,int(.12*SR)))**2
    return mix((0,pat(110,750*p,95*p,125*p,.026),1),(.035,sl,.16),(.105,pat(160,1050*p,135*p,185*p,.02),.6))
def wood(f=420,d=.25): return modes(f,[(1,1,.045),(2.57,.55,.025),(4.9,.25,.012)],d)+noise(d,1500,6000)*env(int(d*SR),.0005,.004)*.4
def stamp(d=.3):                        # rubber stamp: wood arm, then the inked thump on the desk
    return mix((0,wood(900,.08),.25),(.045,modes(105,[(1,1.2,.06),(1.9,.5,.03)],d),1),(.045,noise(.06,400,3500)*env(int(.06*SR),.001,.012),.45))
def bell(n,d=1.1,g=1.):                 # brass counter bell
    return modes(hz(n),[(1,.9,.32*d),(2,.45,.22*d),(3.01,.28,.12*d),(5.4,.16,.05*d)],d)*g
def marimba(n,d=.7): return modes(hz(n),[(1,1,.16),(3.93,.3,.04),(9.2,.1,.012)],d)
def horn(n,d=.5,soft=0.):               # valveless post horn: slides up into the note, brightens as it blows
    t=T(d); f=hz(n)*(1-.05*np.exp(-t/.03))*(1+.004*np.sin(2*np.pi*5.2*t)*np.minimum(1,t/.4)); ph=2*np.pi*np.cumsum(f)/SR
    e=np.minimum(1,t/.035)*np.minimum(1,(d-t)/.07); b=.62+.18*e-soft
    return sum(np.sin(k*ph)*b**(k-1) for k in range(1,14))*e*.5
def boom(f=48,d=1.2): t=T(d); return np.sin(2*np.pi*(f*t+38*.05*(1-np.exp(-t/.05))))*np.exp(-t/.28)+noise(d,40,500)*env(len(t),.002,.12)*.5
def room(x,amt=.18,d=.5):               # one small shared room, so everything sounds in the same place
    ir=noise(d,300,5000)*np.exp(-T(d)/.11); n=len(x)+len(ir); w=np.fft.irfft(np.fft.rfft(x,n)*np.fft.rfft(ir,n),n)
    w*=amt*np.abs(x).max()/max(1e-9,np.abs(w).max()); w[:len(x)]+=x; return w
def bup(f0,f1,d=.13):                   # a dull knock that slides in pitch, so it never reads as a note of the music
    t=T(d*2); f=f1+(f0-f1)*np.exp(-t/.035); return np.sin(2*np.pi*np.cumsum(f)/SR)*env(len(t),.003,d*.45)+noise(d*2,250,1600)*env(len(t),.001,.012)*.5
S={}
for i,b in enumerate((1.,.8,1.2)): S[f'letter_{i+1}']=paper(.13+.02*i,.015,b)
for i,f in enumerate((1.,.92,1.1)): S[f'parcel_{i+1}']=grab(f)
S['ui']=wood(2100,.05)*.6
S['build']=mix((0,wood(300),.8),(.1,wood(360),.8),(.2,stamp(),1.2),(.245,noise(.05,1500,6000)*env(int(.05*SR),.0005,.01),.5))
S['refused']=mix((0,wood(190,.2),1),(.09,wood(160,.2),.8))
pairs=[('A5','D6'),('D6','E6'),('D6','G6'),('E6','A6')]    # each delivery in a streak starts higher. Bells sit above the band's melodies
for i,(a,b) in enumerate(pairs): S[f'deliver_{i+1}']=mix((0,stamp(.2),.8),(.045,noise(.03,2500,9000)*env(int(.03*SR),.0005,.006),.5),(.09,bell(a,.4),.6),(.18,bell(b,.9),.9))
S['misdeliver']=mix((0,card(95,.3),1),(.02,noise(.12,300,1800)*env(int(.12*SR),.002,.03),.7),(.12,bup(420,300),.9),(.3,bup(300,170,.2),1))
call=['A4','D5','E5','A5']
S['quota_met']=mix(*[(i*.125,marimba(n),.5) for i,n in enumerate(call)],*[(i*.125,horn(n,.13 if i<3 else .8),.3) for i,n in enumerate(call)],(.375,bell('A5',1.8),.55),(.375,bell('D5',1.8),.35),(.375,stamp(),.8))
S['run_over']=mix(*[(i*.42,horn(n,.44 if i<3 else 1.3,.22),.55) for i,n in enumerate(['A4','E4','D4','A3'])],(1.26,boom(55,1),.3))
S['raid_horn']=mix((0,horn('A3',.2),.8),(.22,horn('D4',.5),.9),(.8,horn('A3',.2),.8),(1.02,horn('D4',1.3),1),(1.02,horn('A3',1.3),.45),(1.02,horn('D3',1.3),.5))
S['perk']=mix(*[(i*.07,bell(n,1.2),.4) for i,n in enumerate(['A5','D6','E6','A6'])],(0,paper(.25,.1),.5))
S['turret']=mix((0,wood(700,.06),.5),(.025,card(210,.15),.9),(.03,noise(.09,900,6000)*env(int(.09*SR),.001,.02),.5))
S['hammer']=mix((0,noise(.1,500,2500)*env(int(.1*SR),.05,.02),.25),(.07,wood(240,.3),1),(.07,card(85,.3),.9))
t=T(1.0); saw=np.interp(np.cumsum(9+38*t**2)/SR%1,[0,.12,1],[1,-.3,0]); S['windup']=mix((0,np.tanh(3*filt(saw*(.25+.75*t),250,1900)),1),(0,noise(1.0,300,1800)*t**2*.25,1))   # string pulled tight, faster and louder until the hit
S['slam']=mix((0,boom(),1),(0,card(70,.4),.8),(.02,wood(180,.3),.4),(.12,paper(.7,.1),.35))
S['po_damaged']=mix((0,card(80,.3),.9),(.02,bell('D5',1.5),.6),(.02,bell('G#5',1.5),.55),(.32,bell('D5',1.5),.5),(.32,bell('G#5',1.5),.45))
S['mail_in']=mix((0,paper(.12),.7),(.09,paper(.13),.8),(.17,paper(.12),.9),(.27,card(150,.22),1),(.27,noise(.05,900,5000)*env(int(.05*SR),.001,.012),.6))   # a fresh batch drops into the tray
S['clock']=mix(*[(i*.5,wood(980 if i%2 else 1240,.12),1 if i%2==0 else .8) for i in range(4)])   # last ten seconds of a shift
# --- bodies and fights. None of these has a note in it, so they never blend into the music
def whoosh(d,lo,hi,peak=.6):            # air moving past: noise that swells and goes
    t=np.linspace(0,1,int(d*SR)); return noise(d,lo,hi)*np.where(t<peak,t/peak,(1-t)/(1-peak))**2
def thud(f0=120,f1=60,d=.12,bright=700): # something soft and heavy landing
    return bup(f0,f1,d)+noise(d*2,80,bright)*env(int(d*2*SR),.002,.03)*.9
def crunch(d,n,lo=500,hi=5000):         # a run of small cracks, thinning out
    y=np.zeros(int(d*SR))
    for i in range(n):
        at=int(d*SR*.75*(rng.random()**1.6)); c=noise(.03,lo*(1+rng.random()),hi)*env(int(.03*SR),.0005,.004+.006*rng.random()); y[at:at+len(c)]+=c[:len(y)-at]*(.4+.6*rng.random())
    return y
for i,p in enumerate((1.,.88,1.12)):
    S[f'hurt_{i+1}']=mix((0,thud(190*p,85*p,.1,1100),1),(.005,noise(.05,900*p,4000)*env(int(.05*SR),.001,.01),.5),(.05,paper(.12),.35))          # you are hit: a slap and a crumple
    S[f'hit_{i+1}']=mix((0,noise(.04,700*p,3500)*env(int(.04*SR),.0005,.008),.8),(.004,bup(330*p,150*p,.07),.8))                                 # your blow or shot lands: short and dry
    S[f'fall_{i+1}']=mix((0,paper(.14),.5),(.09,thud(140*p,60*p,.1,500),1),(.17,card(110*p,.15),.35))                                            # a raider goes down: a dropped sack
    S[f'step_{i+1}']=mix((0,noise(.07,250,1400*p)*env(int(.07*SR),.006,.014),.7),(0,bup(110*p,70*p,.04),.5))
S['heart']=mix((0,bup(125,62,.1),1),(0,card(150,.1),.35),(.2,bup(105,55,.1),.75),(.2,card(130,.1),.25))
S['down']=mix((0,thud(170,60,.16,800),1),(.16,card(120,.2),.6),(.3,card(95,.2),.5),(.44,card(75,.25),.45),(.12,paper(.6,.05),.5))                # you go down and your bag spills
S['up']=mix((0,bup(150,260,.1),.6),(.12,bup(220,380,.1),.7),(.26,bell('D6',.5),.45),(.36,bell('A6',.8),.5))
S['heal']=mix((0,crunch(.22,26,1800,8000),.7),(.2,paper(.1),.5),(.28,bup(200,340,.09),.8))                                                     # a bandage torn off and patted down
S['swing']=whoosh(.2,500,2600)
S['shot']=mix((0,wood(900,.05),.5),(.004,noise(.09,1200,7000)*env(int(.09*SR),.0008,.014),.9),(.004,bup(520,240,.05),.6))                        # stamp shooter, slingshot
S['cannon']=mix((0,bup(210,70,.16),1),(0,noise(.18,200,2200)*env(int(.18*SR),.002,.045),.8),(.05,paper(.3,.03),.4))                              # mail cannon, bulk mailer: a mail tube going thoomp
S['throw']=mix((0,whoosh(.3,300,1800,.35),1),(.02,paper(.25,.04),.35))
S['blast']=mix((0,boom(52,.9),1),(0,noise(.3,200,3500)*env(int(.3*SR),.001,.07),.8),(.12,paper(.7,.1),.5))
S['arrow']=mix((0,wood(620,.05),.4),(.01,whoosh(.18,1800,7000,.15),.8))
S['crack']=mix((0,wood(230,.18),.9),(.003,crunch(.12,9),.6))                                                                                   # a blow on something you built
S['break']=mix((0,wood(170,.3),.9),(.01,crunch(.5,46,300,5000),1),(.06,wood(240,.2),.5),(.16,wood(140,.3),.7),(.1,thud(120,55,.18,600),.7))
S['warn']=mix(*[(i*.09,bell('D5' if i%2 else 'A5',.3),.5+.05*i) for i in range(9)],(0,card(90,.3),.5))                                          # a hand bell shaken: look around
# --- things in your hands
S['coin']=mix((0,bell('E6',.25),.5),(.06,bell('A6',.35),.6),(0,noise(.02,4000,11000)*env(int(.02*SR),.0005,.003),.3))
S['till']=mix((0,stamp(.2),.9),(.13,bell('E6',.25),.4),(.19,bell('A6',.45),.5),(.19,noise(.02,4000,11000)*env(int(.02*SR),.0005,.003),.3))      # bought or sold
S['pocket']=mix((0,noise(.1,250,1500)*env(int(.1*SR),.012,.025),.8),(.05,bup(150,110,.05),.5))
S['glow']=mix(*[(i*.12,bell(n,1.),.35) for i,n in enumerate(['A5','E6','D6','A6'])],(0,whoosh(.7,3000,9000,.4),.12))                          # a perk lies on the ground
S['chop']=mix((0,wood(260,.16),1),(.002,crunch(.07,7,900,6000),.8),(0,bup(140,80,.08),.6))
S['mine']=mix((0,noise(.03,1500,7000)*env(int(.03*SR),.0004,.005),1),(.002,wood(1150,.05),.5),(.004,thud(170,90,.07,900),.8),(.05,crunch(.14,8,700,3500),.35))
S['dig']=mix((0,whoosh(.16,500,3000,.25),.9),(.05,thud(110,65,.08,500),.6),(.14,noise(.14,900,5000)*env(int(.14*SR),.02,.04),.35))
S['pick']=mix((0,crunch(.2,30,1500,7000),.7),(.04,whoosh(.16,1500,6000),.35))
S['remove']=mix((0,stamp(.2),.6),(.12,wood(340,.2),.7),(.24,wood(250,.25),.8))
S['repair']=mix((0,wood(520,.1),.9),(.13,wood(560,.1),1))
S['mount']=mix((0,wood(300,.1),.5),(.05,noise(.08,300,1800)*env(int(.08*SR),.01,.02),.5),(.12,bell('A6',.3),.35),(.2,bell('A6',.45),.4))
S['page']=mix((0,whoosh(.16,1500,7000,.4),.7),(.1,paper(.1),.6))
S['ping']=mix((0,wood(760,.08),.7),(.11,wood(1010,.1),.9),(.11,bell('E6',.4),.3))
# --- loops: each repeats exactly, so it needs no seam
def loop(d,parts):                      # parts wrap round the end
    n=int(d*SR); y=np.zeros(n)
    for at,x,g in parts:
        i=(int(at*SR)+np.arange(len(x)))%n; np.add.at(y,i,x*g)
    return y
def steady(d,lo,hi): n=int(d*SR); X=np.fft.rfft(rng.normal(size=n)); f=np.fft.rfftfreq(n,1/SR); return np.fft.irfft(X*((f>lo)&(f<hi)),n)/((hi-lo)/SR*2)**.5
LOOP={'bike_loop':loop(1.2,[(i*.1,wood(1500 if i%2 else 1750,.03),.3) for i in range(12)])+steady(1.2,250,1200)*.035,
 'engine_loop':loop(1.2,[(i*.075,bup(105,62,.05),.7 if i%2 else .9) for i in range(16)])+steady(1.2,60,500)*.08,
 'row_loop':loop(2.,[(0,whoosh(.7,200,1600,.35),1),(.05,wood(210,.12),.25),(.9,crunch(.3,10,900,4000),.25)]),
 'belt_loop':loop(1.6,[(i*.2,card(130,.08),.35) for i in range(8)])+steady(1.6,90,700)*.09}
# --- the raid begins: the town's alarm bell, struck on all eight beats of the war drums (music.js wardrums, 156 to 168 bpm), so the two are one sound.
# A cast bell in D with its natural minor third, far below the counter bells of a delivery. Opens 0.1 s before the first strike, as the drums' file does, so the game can start both at once
def town(d=1.9): return np.minimum(1,(d-T(d))/.7)*(modes(hz('D4'),[(.5,.35,.5),(1,.8,.6),(1.2,.55,.42),(1.5,.35,.3),(2,1,.5),(2.52,.3,.2),(3.01,.35,.18),(4.1,.25,.1),(5.4,.14,.05)],d)*env(int(d*SR),.002,5)+np.pad(noise(.03,1500,6000)*env(int(.03*SR),.0005,.005)*.35,(0,int(d*SR)-int(.03*SR))))
S['raid_bell']=mix(*[(.1+2*156/12*np.log(1+(12/156)*b/8)*240/156,town(),(.8,1.)[b%2==0]) for b in range(8)])
for k,x in LOOP.items():
    x=x/np.abs(x).max()*.8; w=wave.open(f'{out}/{k}.wav','wb'); w.setparams((1,2,SR,0,'NONE','')); w.writeframes((x*32767).astype('<i2').tobytes()); w.close()
for k,x in S.items():
    x=room(np.concatenate([x,np.zeros(SR//20)]),.05 if k.startswith('parcel') else .18)
    f=min(len(x),SR//50); x=x.copy(); x[-f:]*=np.linspace(1,0,f); x=x/np.abs(x).max()*.8
    w=wave.open(f'{out}/{k}.wav','wb'); w.setparams((1,2,SR,0,'NONE','')); w.writeframes((x*32767).astype('<i2').tobytes()); w.close()
