"""python3 render.py events.json OUTDIR : plays the notes with FluidSynth + FluidR3 GM (MIT licence) and mixes one file per song.
Each piece is played twice and the second pass is kept, so note tails wrap cleanly over the loop point."""
import sys,json,subprocess,os,wave,random,re,tempfile,numpy as np
from concurrent.futures import ThreadPoolExecutor
from scipy.signal import butter,sosfilt
import mido
SR=44100; HERE=os.path.dirname(os.path.abspath(__file__)); EV=json.load(open(sys.argv[1])); OUT=sys.argv[2]; TMP=tempfile.mkdtemp()
GM=dict(gm_piano=0,gm_glockenspiel=9,gm_vibraphone=11,gm_xylophone=13,gm_acoustic_bass=32,gm_pizzicato_strings=45,gm_string_ensemble_1=48,gm_trombone=57,gm_tuba=58,gm_bassoon=70,gm_clarinet=71,gm_piccolo=72,gm_flute=73,gm_banjo=105,gm_trumpet=56,gm_tenor_sax=66,gm_baritone_sax=67,gm_overdriven_guitar=29,gm_brass_section=61,gm_electric_bass_pick=34,gm_french_horn=60,gm_choir_aahs=52,gm_recorder=74,gm_dulcimer=15,gm_cello=42,gm_contrabass=43,gm_timpani=47,gm_taiko_drum=116)
DR=dict(sh=70,lt=41,bd=36,sd=38,rim=37,hh=42,rd=51,cr=49,tb=54,cp=39)
MIX=dict(lead=-20.5,bass=-26,comp=-28,drums=-29); FULL=dict(prep=-19,delivery=-18,raid=-16.7,boss=-16.4,leadin=-19.2,wardrums=-17,relief=-18.5,winddown=-19.2,payday=-18.5)
MIXES=dict(raid=dict(lead=-18,bass=-21,comp=-27,drums=-23)); MIXES['boss']=MIXES['raid']   # the raid gets a harder rhythm section
def load(f):
    w=wave.open(f); x=np.frombuffer(w.readframes(-1),'<i2').reshape(-1,w.getnchannels())/32768; return np.repeat(x,2,1) if x.shape[1]==1 else x
def save(f,x):
    w=wave.open(f,'wb'); w.setparams((2,2,SR,0,'NONE','')); w.writeframes((np.clip(x,-1,1)*32767).astype('<i2').tobytes()); w.close()
def loud(x):   # K-weighted loudness without gating, close enough for balancing
    y=sosfilt(butter(2,60,'hp',fs=SR,output='sos'),x,axis=0); h=sosfilt(butter(1,1500,'hp',fs=SR,output='sos'),x,axis=0); y=y+.58*h
    return -.69+10*np.log10((y**2).mean(0).sum()+1e-12)
def stem(a):
    p,s=a; E=EV[p]; L=E['seconds']; n=int(round(L*SR)); rnd=random.Random(p+s); mid=mido.MidiFile(ticks_per_beat=1000); tr=mido.MidiTrack(); mid.tracks.append(tr)
    msgs=[(0,0,mido.MetaMessage('set_tempo',tempo=1000000))]; ch={}
    for name,t,d,note,g,pan in E['stems'][s]:
        human=rnd.uniform(-.006,.006); vel=int(max(1,min(127,(g/.8)*92+rnd.uniform(-7,7))))
        for r in((1,) if E['once'] else (0,1)):
            on=max(0,t+r*L+human)
            if name in DR: c,m,d2=9,DR[name],.1
            else:
                k=(name,pan)
                if k not in ch:
                    c=[x for x in range(16) if x!=9][len(ch)]; ch[k]=c; msgs+=[(0,1,mido.Message('program_change',channel=c,program=GM[name])),(0,1,mido.Message('control_change',channel=c,control=10,value=int(pan*127)))]
                c,m,d2=ch[k],int(note),d
            msgs+=[(on,3,mido.Message('note_on',channel=c,note=m,velocity=vel)),(on+max(.04,d2-.01),2,mido.Message('note_off',channel=c,note=m))]
    msgs.append((2*L+3,9,mido.MetaMessage('end_of_track'))); msgs.sort(key=lambda q:q[:2]); last=0
    for t,_,m in msgs: k=int(round(t*1000)); tr.append(m.copy(time=k-last)); last=k
    f=f'{TMP}/{p}_{s}'; mid.save(f+'.mid')
    subprocess.run(['fluidsynth','-ni','-q','-g','.5','-r',str(SR),'-o','synth.reverb.room-size=.35','-o','synth.reverb.level=.35','-o','synth.chorus.active=0','-F',f+'.wav',os.environ.get('SOUNDFONT','/usr/share/sounds/sf2/FluidR3_GM.sf2'),f+'.mid'],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    x=load(f+'.wav'); x=np.pad(x,((0,max(0,2*n+SR-len(x))),(0,0)))[:2*n+SR]
    if s=='lead' and not E['once']:    # even out the lead instruments, section by section
        K=len(E['sections']); q=n//K; y=sosfilt(butter(3,[350,4000],'bp',fs=SR,output='sos'),x,axis=0); lv=np.array([10*np.log10((y[n+i*q:n+(i+1)*q]**2).mean()+1e-12) for i in range(K)]); g=np.clip(np.median(lv)-lv,-9,9)
        env=np.repeat(10**(g/20),q); env=np.resize(np.pad(env,(0,n-len(env)),'edge'),2*n+SR); w=2205; env=np.convolve(np.pad(env,w//2,'edge'),np.ones(w)/w,'same')[w//2:w//2+len(x)]; x=x*env[:,None]
    k=10**((MIXES.get(p,MIX)[s]-loud(x[n:2*n]))/20); tail=x[2*n:2*n+SR]*k*np.linspace(1,0,SR)[:,None]; x=x[n:2*n]*k; return np.concatenate([x,tail if E['once'] else x[:SR]])   # the extra second repeats the opening, so players can loop from any small offset
ONLY=sys.argv[3:] or list(EV); EV={p:EV[p] for p in ONLY}   # name songs after OUTDIR to render just those
jobs=[(p,s) for p in EV for s in EV[p]['stems']]
with ThreadPoolExecutor(4) as ex: R=dict(zip(jobs,ex.map(stem,jobs)))
PRE=SR//10   # every file opens with 0.1 s of what comes before the first beat (silence for a lead-in) and ends with 1 s of what follows the last, so the game can start it early and fade
for p in EV:
    x=sum(R[p,s] for s in EV[p]['stems']); n=len(x)-SR; x*=10**((FULL[p]-loud(x[:n]))/20)
    x=np.concatenate([x[n-PRE:n]*(0 if EV[p]['once'] else 1),x])
    x=np.where(np.abs(x)>.6,np.sign(x)*(.6+.35*np.tanh((np.abs(x)-.6)/.35)),x)   # soft ceiling
    save(f'{TMP}/{p}.wav',x); subprocess.run(['ffmpeg','-v','error','-y','-i',f'{TMP}/{p}.wav','-c:a','libvorbis','-q:a','3',f'{OUT}/{p}.ogg'],check=True)
    e=EV[p]; print(p,'length',round(e['seconds'],4),'bar',round(240/e['bpm'],4),'sections',len(e['sections']),e['stages'])
