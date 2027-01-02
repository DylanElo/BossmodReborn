from pathlib import Path
import sys
folder=Path(__file__).resolve().parent
root=folder.parents[1]
src=(root/'BossMod/Integrations/IPCProvider.Timeline.cs').read_text(encoding='utf-8-sig')
start=src.index('    private PlanExecution.StateData? CurrentStateData(')
end=src.index(';',start)+1
output='// Exact production method extracted by extract_timeline.py.\nusing BossMod.Autorotation;\nnamespace BossMod;\nsealed partial class IPCProvider\n{\n'+src[start:end]+'\n}\n'
target=folder/'TimelineSlice.cs'
if '--check' in sys.argv:
    if target.read_text()!=output: raise SystemExit('Timeline source differs')
    print('PASS exact production timeline slice matches')
    print('RESULT 1 passed / 0 failed')
else: target.write_text(output)
