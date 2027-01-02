"""Static production callsite guard. This does not execute native hooks."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
def src(path): return (root/path).read_text(encoding='utf-8-sig')
def contains(path,*patterns):
    source=src(path)
    for pattern in patterns: assert pattern in source, (path, pattern)
    print("PASS",path)
for p in (root/'BossMod/Game').glob('WorldStateGameSync*.cs'):
    assert '_globalOps' not in p.read_text(encoding='utf-8-sig')
    assert '_actorOps' not in p.read_text(encoding='utf-8-sig')
contains('BossMod/Game/WorldStateGameSync.cs','_events.DispatchGlobal(_ws.Execute)','_ws.InvalidateObservation();','_events.Invalidate("world sync", e);','if (!_ws.ObservationValid)')
contains('BossMod/Game/WorldStateGameSync.Actors.cs','_events.DispatchActor(instanceID, _ws.Execute);','_events.RemoveUnknownActors')
contains('BossMod/Game/WorldStateGameSync.Network.cs','_events.EnqueueGlobal','_events.EnqueueActor')
contains('BossMod/Plugin/FrameUpdate.cs','if (!ws.ObservationValid || !SyncWorld())','amex.AutoQueue = default;','hints.Clear();','Camera.Instance?.ClearInvalidObservationPrimitives();')
contains('BossMod/Plugin/Plugin.cs','_movementOverride = new(_dalamud, () => _ws.ObservationValid);','_broadcast?.ReleaseHeldInputs(final: true);')
contains('BossMod/Integrations/Broadcast.cs','_held.Observe(vk, pressed, GetRecipients, PostTracked, ReportAbandoned);','_held.ReleaseAll(PostTracked, ReportAbandoned);','GetWindowThreadProcessId')
contains('BossMod/Plugin/FrameUpdate.cs','broadcast.ReleaseHeldInputs();')
assert '.Sum(' not in src('BossMod/Game/WorldEventDispatch.cs')
contains('BossMod/Game/Camera.cs','ClearWorldPrimitives();','UpdateScreenRiskBorder(false, false, default, 0f);')
contains('BossMod/Integrations/IPCProvider.cs','if (!_bossmod.WorldState.ObservationValid)','e.Name == "Disposed"','name == "Disposed"')
contains('BossMod/Integrations/IPCProvider.cs','Interlocked.Exchange(ref _planAuthorityRevoked, 1) == 0','_sendPlanAuthorityRevocation?.Invoke();','if (name == "Plan.ActionsChanged")','return () => Enqueue(provider, name, provider.SendMessage);')
contains('BossMod/Integrations/IPCProvider.Plans.cs','var actionsChanged = Event("Plan.ActionsChanged");','planner.PlannedActionsChanged += actionsChanged;')
a=src('BossMod/Game/ActionManagerEx.cs')
for name,hook in [('UpdateDetour','_updateHook'),('UseActionDetour','_useActionHook'),('UseActionLocationDetour','_useActionLocationHook'),('UseBozjaFromHolsterDirectorDetour','_useBozjaFromHolsterDirectorHook'),('UsePomanderDetour','_usePomanderHook'),('UseStoneDetour','_useStoneHook'),('ProcessPacketActionEffectDetour','_processPacketActionEffectHook'),('SetAutoAttackStateDetour','_setAutoAttackStateHook')]:
    start=a.index(' '+name+'(')
    first=a.index('{',start)
    guard=a[first:first+450]
    assert 'if (!_ws.ObservationValid)' in guard and hook+'.Original(' in guard, name
    print('PASS native guard (static only)', name)
contains('BossMod/Game/MovementOverride.cs','if (!_observationValid())','_observationValid() && _forcedControlState != null')
contains('BossMod/Game/ActionManagerEx.cs','_updateHook.Original(self);\n        if (!_ws.ObservationValid)','if (!_ws.ObservationValid)\n            return ret;')
print('Static wiring checked; native signature/build, hook execution and integration remain separate.')
