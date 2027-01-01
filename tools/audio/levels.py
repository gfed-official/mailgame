"""python3 levels.py RAWDIR OUTDIR [NAME...] : sets each effect (or only the named ones) to its group's loudness (doc 13 §3) with ffmpeg."""
import re,subprocess,sys
from concurrent.futures import ThreadPoolExecutor
RAW,OUT=sys.argv[1:3]; ONLY=sys.argv[3:]
GROUPS={-13:'raid_horn po_damaged windup slam',-15:'raid_bell',-16:'hurt_1 hurt_2 hurt_3 down blast warn',
        -17:'deliver_1 deliver_2 deliver_3 deliver_4 misdeliver quota_met run_over perk clock up break',
        -19:'build refused turret hammer parcel_1 parcel_2 parcel_3 mail_in heart hit_1 hit_2 hit_3 fall_1 fall_2 fall_3 cannon heal till ping crack chop mine dig pick',
        -21:'shot throw arrow remove repair mount coin glow',-24:'letter_1 letter_2 letter_3 ui swing pocket page',-30:'step_1 step_2 step_3',
        -28:'bike_loop engine_loop row_loop',-33:'belt_loop'}
def momentary(f):   # the loudest 0.4 s, in LUFS
    e=subprocess.run(['ffmpeg','-hide_banner','-i',f,'-af',('aloop=loop=3:size=200000,' if '_loop' in f else 'apad=pad_dur=1,')+'ebur128','-f','null','-'],capture_output=True,text=True).stderr
    return max(float(x) for x in re.findall(r'M:\s*(-?[\d.]+)',e))
def one(job):
        target,n=job
        gain=target-momentary(f'{RAW}/{n}.wav')
        subprocess.run(['ffmpeg','-v','error','-y','-i',f'{RAW}/{n}.wav','-af',f'volume={gain:.2f}dB'+('' if '_loop' in n else ',alimiter=limit=0.89:level=0'),'-c:a','pcm_s16le','-ar','44100',f'{OUT}/{n}.wav'],check=True)
        return n,target,momentary(f'{OUT}/{n}.wav')
JOBS=[(t,n) for t,ns in GROUPS.items() for n in ns.split() if not ONLY or n in ONLY]
missing=set(ONLY)-{n for _,n in JOBS}
if missing: sys.exit(f'no loudness set for {" ".join(sorted(missing))}: add each to a group in levels.py')
with ThreadPoolExecutor(4) as ex:
    for r in ex.map(one,JOBS): print(f'{r[1]}: target {r[0]}, now {r[2]} LUFS')
