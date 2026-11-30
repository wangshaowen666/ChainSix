using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using Luban;
using cfg;

class Program
{
    static readonly string ProjectRoot = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DataTables", "gen.sh"))) dir = dir.Parent;
        return dir?.FullName ?? throw new Exception("请在项目目录运行测试");
    }
    static ByteBuf LoadSixLineTable(string name)
    {
        string path = Path.Combine(ProjectRoot, "Assets/Res/LubanData/Bin/SixLine", name + ".bytes");
        return new ByteBuf(File.ReadAllBytes(path));
    }
    static DSixLineRule Rules(params (int index, int value)[] changes)
    {
        var v = new[] { 1,12,10,2,5,6,10,250,80,1000,3,5,2 };
        foreach(var c in changes) v[c.index]=c.value;
        var buf=new ByteBuf(); foreach(var x in v) buf.WriteInt(x);
        return new DSixLineRule(new ByteBuf(buf.CopyData()));
    }
    static void Assert(bool ok, string msg) { if(!ok) throw new Exception(msg); }
    static object Call(SixLineLogic l,string name,params object[] args) => typeof(SixLineLogic).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(l,args);
    static SixLineLogic New(long seed=17) => new SixLineLogic(seed,Rules());
    static void Test(string n, Action body) { body(); Console.WriteLine("PASS "+n); }
    static void Main()
    {
        Test("Luban binary + configured geometry",()=>{
            var tables=new Tables(LoadSixLineTable);
            var l=new SixLineLogic(1,tables.TbSixLineRule.Get(1));Assert(l.TotalCells==114,"default board");
            foreach(var size in new[]{(6,6),(13,11),(32,20)}) {
                l=new SixLineLogic(1,Rules((1,size.Item1),(2,size.Item2)));
                Assert(l.TotalCells == (size.Item1/2)*(size.Item2*2-1)+(size.Item1%2)*size.Item2,"board allocation");
                for(int r=0;r<l.Rows;r++) for(int c=0;c<l.RowCells(r);c++) for(int d=0;d<6;d++) {
                    var n=l.Neighbor(r,c,d); Assert(n>=-1&&n<l.TotalCells,"neighbor bounds");
                }
            }
        });
        Test("reference rules and honeycomb contact metric", () =>
        {
            var tables = new Tables(LoadSixLineTable);
            var logic = new SixLineLogic(1, tables.TbSixLineRule.Get(1));
            Assert(logic.Rows == 12 && logic.Columns == 10 && logic.ClearCount == 6 && logic.ColorMax == 5, "reference rules changed");
            Assert(logic.GraceFrames == 4, "reference landing grace changed");
            var half = Fix.FromDouble(.5);
            var distanceSquared = half * half + SixLineLogic.RowPitch * SixLineLogic.RowPitch;
            Assert(Math.Abs(distanceSquared.Raw - Fix.One.Raw) <= 2, "triangle is not equilateral");
            var p = logic.Players[0];
            p.Board.Set(0, 2, 1);
            var clamped = (Fix)Call(logic, "ClampXByBalls", p, 0, Fix.Zero, Fix.One, Fix.One, 1);
            Assert(clamped > Fix.FromDouble(.5) && clamped < Fix.FromDouble(.6), "collision ignored honeycomb row pitch");
        });
        Test("configured fall speed advances by time since match start", () =>
        {
            var tables = new Tables(LoadSixLineTable);
            var stages = tables.TbSixLineFallSpeed.DataList;
            var logic = new SixLineLogic(1, tables.TbSixLineRule.Get(1), stages);
            const int firstFrame = 5000;
            var triangle = logic.Players[0].Tri;
            var startY = triangle.Y;
            Fix Speed(cfg.DSixLineFallSpeed stage) => Fix.FromInt(stage.FallSpeedMilli) / Fix.FromInt(1000);
            logic.Tick(firstFrame, null);
            Assert(triangle.Y == startY - Speed(stages[0]), "absolute frame number skipped the opening speed");
            for (int i = 1; i < stages.Count; i++)
            {
                var stage = stages[i];
                var boundary = firstFrame + stage.StartSeconds * (1000 / SixLineLogic.LogicFrameMs);
                triangle.Y = startY;
                logic.Tick(boundary - 1, null);
                Assert(triangle.Y == startY - Speed(stages[i - 1]), "speed changed before the stage boundary");
                triangle.Y = startY;
                logic.Tick(boundary, null);
                Assert(triangle.Y == startY - Speed(stage), "active piece did not accelerate at the boundary");
            }
            triangle.Y = startY;
            var lateFrame = firstFrame + stages[stages.Count - 1].StartSeconds * (1000 / SixLineLogic.LogicFrameMs) + 500;
            logic.Tick(lateFrame, new[] { new SlInput { PlayerIndex = 0, OpType = SlOp.FastDrop } });
            Assert(triangle.Y == startY - logic.FastFallSpeed && logic.SlowFallSpeed == Speed(stages[stages.Count - 1]),
                "final stage or manual fast drop changed unexpectedly");
        });
        Test("only special shapes count toward attacks", () =>
        {
            var logic = New();
            var attacker = logic.Players[0];
            var defender = logic.Players[1];
            attacker.RoundCount = 3;
            attacker.RoundPatterns[0] = 1;
            attacker.RoundPatterns[1] = 2;
            attacker.RoundClusters[0] = 4;
            attacker.RoundClusters[1] = 5;
            attacker.RoundClusters[2] = 3;
            Call(logic, "ResolveGarbage");
            Assert(attacker.SentThisFrame == 10 && defender.PendingGarbage == 10 && defender.TotalReceived == 0,
                "only the shape rounds should attack: 3 + (5+2)");
        });
        Test("special cross sends double attack",()=>{
            var l=New();var p=l.Players[0];p.Board.Set(0,0,1);p.Board.Set(0,1,1);p.Board.Set(0,2,1);p.Board.Set(0,3,1);p.Board.Set(0,4,1);p.Board.Set(0,5,1);
            for(int r=1;r<6;r++) p.Board.Set(r,r/2,1);
            Call(l,"SettleChains",p);Assert(p.RoundPatterns[0]>=2,"cross patterns");
            Call(l,"ResolveGarbage");Assert(p.SentThisFrame>=5,"cross bonus");
        });
        Test("six-ball lines on all three axes attack once", () =>
        {
            foreach (var direction in new[] { 0, 2, 3 })
            {
                var logic = new SixLineLogic(17, Rules((5, 5)));
                var player = logic.Players[0];
                int row = 0, col = direction == 3 ? 5 : 2;
                for (int i = 0; i < 6; i++)
                {
                    if (i == 5)
                    {
                        var summary = new object[] { player, 0 };
                        Assert((int)Call(logic, "ScanSpecial", summary) == 0, "five balls triggered special attack");
                    }
                    player.Board.Set(row, col, 1);
                    if (direction == 0)
                    {
                        col++;
                        continue;
                    }
                    if (direction == 2 && !SixLineLogic.RowIsWide(row))
                        col++;
                    if (direction == 3 && SixLineLogic.RowIsWide(row))
                        col--;
                    row++;
                }
                Call(logic, "SettleChains", player);
                Call(logic, "ResolveGarbage");
                Assert(player.SentThisFrame == 3, "a straight six must produce one special attack");
            }
        });
        Test("ordinary cluster, actual cascade and six special shapes",()=>{
            var l=New();var p=l.Players[0];
            foreach(var cell in new[]{(0,0),(0,1),(0,2),(1,0),(1,1),(2,0)})p.Board.Set(cell.Item1,cell.Item2,1);
            Call(l,"SettleChains",p);Assert(p.RoundCount==1&&p.RoundPatterns[0]==0&&p.RoundCells[0]==6,"ordinary cluster");
            Call(l,"ResolveGarbage");Assert(p.SentThisFrame==0&&l.Players[1].PendingGarbage==0,"ordinary clear attacked");
            l=New();p=l.Players[0];for(int c=0;c<6;c++)p.Board.Set(0,c,1);
            for(int c=0;c<3;c++){p.Board.Set(2,c,2);p.Board.Set(4,c,2);}
            Call(l,"SettleChains",p);Assert(p.RoundCount==2&&p.RoundCells[0]==6&&p.RoundCells[1]==6,"cascade didn't rescan");
            Call(l,"ResolveGarbage");Assert(p.SentThisFrame==3,"ordinary cascade round added an attack");
            for(int phase=0;phase<2;phase++)foreach(bool reverse in new[]{false,true}){
                l=New();p=l.Players[0];int row=reverse?phase+2:phase;int d=reverse?-1:1;
                int c=1;bool wide=SixLineLogic.RowIsWide(row);int mid=wide?c:c+1;int tip=wide?c+1:c+2;
                for(int x=c;x<c+3;x++)p.Board.Set(row,x,1);
                p.Board.Set(row+d,mid,1);p.Board.Set(row+d,mid+1,1);p.Board.Set(row+2*d,tip,1);
                object[] args={p,0};var mask=(int)Call(l,"ScanSpecial",args);Assert(mask==1&&(int)args[1]>=1,"pyramid phase");
            }
            for(int phase=0;phase<2;phase++)foreach(int center in new[]{0,3}){
                l=New();p=l.Players[0];int top=phase+2;int c=2;bool wide=SixLineLogic.RowIsWide(top);
                p.Board.Set(top,c,1);p.Board.Set(top,c+1,1);p.Board.Set(top-2,c,1);p.Board.Set(top-2,c+1,1);
                p.Board.Set(top-1,wide?c-1:c,1);p.Board.Set(top-1,wide?c+1:c+2,1);p.Board.Set(top-1,wide?c:c+1,center);
                object[] args={p,0};Assert((int)Call(l,"ScanSpecial",args)==1,"ring depends on center or phase");
            }
        });
        Test("no repeated attack next tick",()=>{
            var l=New();var p=l.Players[0];p.RoundCount=1;p.RoundPatterns[0]=1;
            Call(l,"ResolveGarbage");var pending=l.Players[1].PendingGarbage;
            l.Tick(1,null);Assert(pending==3&&l.Players[1].PendingGarbage==pending&&p.RoundCount==0&&p.SentThisFrame==0,"stale result repeated");
        });
        Test("hexagon lights before the rest of its color clears", () =>
        {
            var logic = New();
            var player = logic.Players[0];
            foreach (var cell in new[] { (0, 2), (0, 3), (1, 1), (1, 3), (2, 2), (2, 3), (0, 8) })
                player.Board.Set(cell.Item1, cell.Item2, 4);
            player.Board.Set(1, 2, 3);
            Call(logic, "BeginPresentation", player);
            var center = player.Board.PieceIds[logic.RowStart(1) + 2];
            var unrelatedGreen = player.Board.PieceIds[logic.RowStart(0) + 8];
            Call(logic, "SettleChains", player);
            int patternCount = 0, collected = 0;
            for (int i = 0; i < player.VisualEventCount; i++)
            {
                var visual = player.VisualEvents[i];
                if (visual.Kind == SlVisualKind.Clear)
                {
                    Assert(visual.PieceId != center && visual.Special, "special color filter cleared the center of the wrong color");
                    if (visual.Pattern)
                    {
                        patternCount++;
                        Assert(visual.StartFrame == 0 && visual.PieceId != unrelatedGreen, "hexagon did not light first");
                    }
                    else
                    {
                        collected++;
                        Assert(visual.PieceId == unrelatedGreen && visual.StartFrame > 0, "remote ball missed the second phase");
                    }
                }
                if (visual.Kind == SlVisualKind.Fall)
                    Assert(visual.StartFrame >= SixLineLogic.ClearFrames + 2, "settling interrupted the full-color clear");
            }
            Assert(patternCount == 6 && collected == 1, "hexagon and color clear were not represented separately");
        });
        Test("settling leaves no unsupported balls above the floor",()=>{
            foreach(var config in new[]{Rules(),Rules((1,13),(2,9))}){
                var l=new SixLineLogic(1,config);var p=l.Players[0];p.Board.Set(1,2,1);Call(l,"SettlePass",p);
                Assert(p.Board.Get(1,2)==0&&p.Board.Get(0,2)==1,"narrow bottom row floated");
                var random=new XRng(123);for(int r=2;r<l.Rows;r++)for(int c=0;c<l.RowCells(r);c++)
                    if(random.NextInt(3)==0)p.Board.Set(r,c,random.NextInt(1,6));
                Call(l,"SettlePass",p);
                for(int r=1;r<l.Rows;r++)for(int c=0;c<l.RowCells(r);c++)if(p.Board.Get(r,c)!=0){
                    int a=l.Neighbor(r,c,5),b=l.Neighbor(r,c,4);
                    Assert((a<0||p.Board.Cells[a]!=0)&&(b<0||p.Board.Cells[b]!=0),"unsupported ball remains");
                }
            }
        });
        Test("danger zone warns before ceiling loss and terminal freeze", () =>
        {
            var logic = New();
            var board = logic.Players[0].Board;
            board.Set(logic.Rows - 2, 0, 1);
            logic.Tick(1, null);
            Assert(!logic.GameOver, "entering the warning zone must leave time to recover");
            board.Set(logic.Rows - 1, 0, 1);
            logic.Tick(2, null);
            Assert(logic.GameOver && logic.WinnerIndex == 1, "ceiling loss did not pick the opponent");
            var hash = logic.StateHash();
            logic.Tick(3, null);
            Assert(hash == logic.StateHash(), "terminal state changed");

            logic = New();
            foreach (var player in logic.Players)
                player.Board.Set(logic.Rows - 1, 0, 1);
            logic.Tick(1, null);
            Assert(logic.GameOver && logic.WinnerIndex == -1, "simultaneous ceiling loss must draw");
        });
        Test("endless has one board, clears shapes without attacks and ends at the ceiling", () =>
        {
            var logic = new SixLineLogic(17, Rules(), endless: true);
            Assert(logic.Players.Count == 1, "endless created an opponent");
            var player = logic.Players[0];
            for (int col = 0; col < 6; col++)
                player.Board.Set(0, col, 1);

            var fast = new[] { new SlInput { PlayerIndex = 0, OpType = SlOp.FastDrop } };
            var frame = 1;
            for (; frame < 50; frame++)
            {
                logic.Tick(frame, fast);
                if (player.LockedThisFrame)
                    break;
            }
            Assert(player.LockedThisFrame && player.RoundPatterns[0] >= 1 && player.RoundCells[0] >= 6,
                "endless did not resolve the six-ball clear");
            Assert(!logic.GameOver && player.TotalSent == 0 && player.PendingGarbage == 0,
                "endless resolved versus garbage or ended after an ordinary lock");
            logic.Tick(++frame, new[] { new SlInput { PlayerIndex = 1, OpType = SlOp.MoveLeft } });
            Assert(logic.LastReject == SixLineLogic.RejectReason.BadPlayerIndex, "endless accepted opponent input");
            player.Board.Set(logic.Rows - 1, 0, 1);
            logic.Tick(++frame, null);
            Assert(logic.GameOver && player.Lost && logic.WinnerIndex == -1, "endless ceiling result was incorrect");
        });
        Test("out of board lock cannot discard balls silently",()=>{
            var l=New();var p=l.Players[0];p.Tri.Y=Fix.FromInt(l.Rows);Call(l,"Collapse",p);Call(l,"CheckGameOver");
            Assert(p.Overflow&&l.GameOver&&l.WinnerIndex==1,"overflow not lost");
        });
        Test("garbage waits for the defender's current piece and landing tracks", () =>
        {
            var logic = New();
            var attacker = logic.Players[0];
            var defender = logic.Players[1];
            attacker.RoundCount = 1;
            attacker.RoundPatterns[0] = 1;
            Call(logic, "ResolveGarbage");
            var sequence = defender.SeqPos;
            for (int frame = 1; frame <= 8; frame++)
                logic.Tick(frame, null);
            Assert(defender.PendingGarbage == 3 && defender.TotalReceived == 0
                && defender.Tri.State == SixLineLogic.PieceState.Falling, "warning expired before the defender landed");

            MakeResting(defender);
            logic.Tick(9, null);
            var dropFrame = defender.GarbageReadyFrame;
            Assert(dropFrame > 9 && defender.PendingGarbage == 3 && defender.TotalReceived == 0,
                "garbage was applied on the lock frame");
            logic.Tick(dropFrame - 1, null);
            Assert(defender.PendingGarbage == 3 && defender.TotalReceived == 0 && defender.SeqPos == sequence,
                "garbage interrupted a landing track");
            logic.Tick(dropFrame, null);
            Assert(defender.PendingGarbage == 0 && defender.TotalReceived == 3 && defender.PresentationFrame == dropFrame,
                "garbage did not start after landing");
            Assert(defender.ResolveUntilFrame == dropFrame + defender.VisualEndFrame + 2 && defender.SeqPos == sequence,
                "garbage tracks did not extend the original spawn rule");
        });
        Test("same-frame mutual attacks both show their warning before delivery", () =>
        {
            var logic = New();
            foreach (var player in logic.Players)
            {
                for (int col = 4; col < 10; col++)
                    player.Board.Set(0, col, 1);
                MakeResting(player);
            }

            logic.Tick(1, null);
            var dropFrame = 0;
            foreach (var player in logic.Players)
            {
                Assert(player.SentThisFrame == 3 && player.PendingGarbage == 3 && player.TotalReceived == 0,
                    "mutual hit skipped the warning");
                Assert(player.GarbageWarningUntilFrame >= 7, "warning was too short");
                dropFrame = Math.Max(dropFrame, Math.Max(player.GarbageReadyFrame, player.GarbageWarningUntilFrame));
            }
            logic.Tick(dropFrame, null);
            Assert(logic.Players[0].TotalReceived == 3 && logic.Players[1].TotalReceived == 3, "sequential bias");
        });
        Test("garbage overflow is checked when the batch arrives", () =>
        {
            var logic = New();
            var defender = logic.Players[1];
            defender.Tri.State = SixLineLogic.PieceState.None;
            defender.PendingGarbage = logic.TotalCells + 1;
            defender.GarbageReadyFrame = 1;
            logic.Tick(1, null);
            Assert(logic.GameOver && logic.WinnerIndex == 0, "garbage should lose");
        });
        Test("attack during landing warns and delivers before the next piece", () =>
        {
            var logic = New();
            var attacker = logic.Players[0];
            var defender = logic.Players[1];
            MakeResting(defender);
            logic.Tick(1, null);
            var sequence = defender.SeqPos;
            var originalSpawn = defender.ResolveUntilFrame;
            MakeResting(attacker);
            for (int col = 4; col < 10; col++)
                attacker.Board.Set(0, col, 1);
            logic.Tick(2, null);
            var dropFrame = defender.GarbageWarningUntilFrame;
            Assert(dropFrame > originalSpawn && defender.PendingGarbage == 3, "first warning should hold the spawn");
            logic.Tick(originalSpawn, null);
            Assert(defender.SeqPos == sequence && defender.TotalReceived == 0, "warning was bypassed by the old spawn deadline");
            logic.Tick(dropFrame, null);
            Assert(defender.TotalReceived == 3 && defender.SeqPos == sequence, "queued attack missed the landing window");
            logic.Tick(defender.ResolveUntilFrame, null);
            Assert(defender.SeqPos == sequence + 3, "next piece failed to spawn after the garbage tracks");
        });
        Test("same nth piece despite different drop timing + long stream allocation",()=>{
            var l=New();var a=l.Players[0];var b=l.Players[1];
            var colors=new int[200,3];for(int n=0;n<200;n++){for(int c=0;c<3;c++)colors[n,c]=a.Tri.Colors[c];Call(l,"DrawNext",a);}
            for(int n=0;n<200;n++){for(int c=0;c<3;c++)Assert(colors[n,c]==b.Tri.Colors[c],"sequence divergence");Call(l,"DrawNext",b);}
            for(int n=0;n<50;n++)Call(l,"DrawNext",a);
            var draw=(Action<SixLineLogic.Player>)typeof(SixLineLogic).GetMethod("DrawNext",BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate(typeof(Action<SixLineLogic.Player>),l);
            draw(a);long start=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<100000;n++)draw(a);
            Assert(GC.GetAllocatedBytesForCurrentThread()-start==0,"piece stream allocates");
        });
        Test("deterministic full games for multiple seeds and configurations",()=>{
            var inputs=new List<SlInput>(8);var rng=new XRng(7301);int ended=0;
            foreach(var config in new[]{Rules(),Rules((1,14),(2,12),(5,5)),Rules((1,13),(2,9))})
            for(int seed=1;seed<=12;seed++){
                var a=new SixLineLogic(seed,config);var b=new SixLineLogic(seed,config);
                for(int f=1;f<=20000&&!a.GameOver;f++){
                    inputs.Clear();for(int i=0;i<2;i++){
                        inputs.Add(new SlInput{PlayerIndex=i,OpType=SlOp.FastDrop});
                        var op=rng.NextInt(8);if(op<4)inputs.Add(new SlInput{PlayerIndex=i,OpType=op+1});
                    }
                    a.Tick(f,inputs);b.Tick(f,inputs);Assert(a.StateHash()==b.StateHash(),"replay mismatch");
                    for (int i = 0; i < 2; i++) if (a.Players[i].LockedThisFrame)
                    {
                        Assert(a.Players[i].VisualEventCount == b.Players[i].VisualEventCount, "motion count mismatch");
                        for (int e = 0; e < a.Players[i].VisualEventCount; e++)
                            Assert(a.Players[i].VisualEvents[e].Equals(b.Players[i].VisualEvents[e]), "motion replay mismatch");
                    }
                }
                Assert(a.GameOver,"never ends");ended++;
            }
            Console.WriteLine("  completed games: "+ended);
        });
        Test("continuous contact never pulls the falling triangle upward", () =>
        {
            var logic = New(); var p = logic.Players[0];
            p.Board.Set(0, 4, 1); p.Tri.X = Fix.FromDouble(3.2);
            var previous = p.Tri.Y;
            var ops = new List<SlInput> { new SlInput { PlayerIndex = 0, OpType = SlOp.FastDrop } };
            for (int f = 1; f < 30 && p.Tri.State == SixLineLogic.PieceState.Falling; f++)
            {
                logic.Tick(f, ops);
                Assert(p.Tri.Y <= previous, "contact snapped upward"); previous = p.Tri.Y;
            }
            Assert(p.Tri.State == SixLineLogic.PieceState.Resting && p.Tri.Y.Raw % Fix.One.Raw != 0, "contact snapped to integer row");
            logic = New(); p = logic.Players[0];
            var center = p.Tri.Y + Fix.FromInt(5) / Fix.FromInt(6);
            Assert((bool)Call(logic, "TryRotate", p, 1), "rotation rejected in empty board");
            var nextCenter = p.Tri.Y + Fix.FromInt(7) / Fix.FromInt(6);
            Assert(Math.Abs(center.Raw - nextCenter.Raw) <= 2, "rotation moved triangle center");
        });
        Test("acceleration on contact locks after release without adding delay", () =>
        {
            var logic = New();
            var player = logic.Players[0];
            player.Tri.Y = Fix.FromDouble(.4);
            logic.Tick(1, new[] { new SlInput { PlayerIndex = 0, OpType = SlOp.FastDrop } });
            Assert(player.Tri.State == SixLineLogic.PieceState.Resting && player.Tri.Y == Fix.Zero,
                "fast drop skipped the contact frame");
            logic.Tick(2, null);
            Assert(player.LockedThisFrame && player.Tri.State == SixLineLogic.PieceState.None,
                "released fast drop incorrectly resumed the normal lock wait");

            logic = New();
            player = logic.Players[0];
            player.Tri.Y = logic.SlowFallSpeed;
            logic.Tick(1, null);
            Assert(player.Tri.State == SixLineLogic.PieceState.Resting && player.RestEndFrame == 1 + logic.GraceFrames,
                "ordinary contact lost its adjustment window");
            logic.Tick(2, new[] { new SlInput { PlayerIndex = 0, OpType = SlOp.MoveRight } });
            Assert(player.Tri.X == Fix.FromInt(4) + logic.MoveSpeed && !player.LockedThisFrame,
                "the adjustment window blocked movement");
        });
        Test("upright triangle lands intact beside a floor pile", () =>
        {
            foreach (var mirrored in new[] { false, true })
            {
                var logic = New();
                var player = logic.Players[0];
                var edge = logic.Columns - 1;
                const int rightFloorSlot = 5;
                var floorSlot = mirrored ? edge - rightFloorSlot - 1 : rightFloorSlot;
                for (int c = 0; c <= 4; c++)
                    player.Board.Set(0, mirrored ? edge - c : c, 1 + c % 3);
                player.Board.Set(1, mirrored ? logic.RowCells(1) - 1 - 3 : 3, 1);
                var tri = player.Tri;
                tri.X = Fix.FromInt(floorSlot) + Fix.FromDouble(mirrored ? .25 : -.25);
                tri.Colors[0] = tri.Colors[2] = 5;
                tri.Colors[1] = 4;
                var inputs = mirrored ? null : new[] { new SlInput { PlayerIndex = 0, OpType = SlOp.FastDrop } };
                for (int frame = 1; frame <= 200 && !player.LockedThisFrame; frame++)
                    logic.Tick(frame, inputs);

                Assert(player.LockedThisFrame && !player.Overflow, "triangle did not lock");
                Assert(player.Board.PieceIds[logic.RowStart(0) + floorSlot] == tri.PieceIds[1], "left green ball missed the floor");
                Assert(player.Board.PieceIds[logic.RowStart(0) + floorSlot + 1] == tri.PieceIds[2], "right purple ball missed the floor");
                Assert(player.Board.PieceIds[logic.RowStart(1) + floorSlot] == tri.PieceIds[0], "top purple ball left the triangle");
                var slideCount = 0;
                var fallCount = 0;
                for (int i = 0; i < player.VisualEventCount; i++)
                {
                    var motion = player.VisualEvents[i];
                    if (Array.IndexOf(tri.PieceIds, motion.PieceId) < 0)
                        continue;
                    Assert(motion.ToY <= motion.FromY && motion.Kind != SlVisualKind.Roll, "floor landing broke up the triangle");
                    if (motion.Kind == SlVisualKind.Place)
                    {
                        Assert(motion.StartFrame == 0 && motion.FromY == motion.ToY, "floor slide lifted the triangle");
                        slideCount++;
                    }
                    if (motion.Kind == SlVisualKind.Fall)
                    {
                        Assert(motion.StartFrame == SixLineLogic.SnapFrames && motion.FromX == motion.ToX, "triangle did not fall together");
                        fallCount++;
                    }
                }
                Assert(slideCount == 3 && fallCount == 3, "incomplete rigid landing path");
            }
        });
        Test("wall-side snap follows a clear path around the support", () =>
        {
            var logic = New();
            var p = logic.Players[0];
            var rows = new[] { "2205514334", "000330052", "0000500000" };
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                    p.Board.Set(r, c, rows[r][c] - '0');
            p.Tri.X = Fix.Zero;
            p.Tri.Y = (Fix)Call(logic, "ContactY", p, 0, Fix.Zero, Fix.FromInt(logic.Rows));
            Assert(!(bool)Call(logic, "LockSegmentClear", p, Fix.Zero, p.Tri.Y, Fix.FromDouble(.5), Fix.One),
                "direct snap clips the first floor ball");
            Call(logic, "Collapse", p);
            Assert(!p.Overflow, "triangle could have taken a clear route");
            var leftBall = p.Tri.PieceIds[1];
            var first = Array.FindIndex(p.VisualEvents, 0, p.VisualEventCount, e => e.PieceId == leftBall);
            Assert(first >= 0 && first + 1 < p.VisualEventCount, "missing detour for the supported ball");
            var a = p.VisualEvents[first];
            var b = p.VisualEvents[first + 1];
            Assert(a.Kind == SlVisualKind.Place && a.FromY == a.ToY && a.ToX > a.FromX, "first leg must move off the support");
            Assert(b.Kind == SlVisualKind.Fall && b.PieceId == leftBall && b.FromX == a.ToX && b.FromY == a.ToY
                && b.ToX == b.FromX && b.ToY < b.FromY, "second leg must drop without cutting the corner");
        });
        Test("special hints mark one or two empty cells in each six-ball shape", () =>
        {
            var shapes = new[]
            {
                new[] { (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6) },
                new[] { (0, 2), (1, 2), (2, 3), (3, 3), (4, 4), (5, 4) },
                new[] { (0, 6), (1, 5), (2, 5), (3, 4), (4, 4), (5, 3) },
                new[] { (0, 2), (0, 3), (0, 4), (1, 2), (1, 3), (2, 3) },
                new[] { (3, 1), (3, 2), (3, 3), (2, 2), (2, 3), (1, 3) },
                new[] { (0, 2), (0, 3), (1, 1), (1, 3), (2, 2), (2, 3) },
            };
            var logic = New();
            var player = logic.Players[0];
            var board = player.Board;
            var hints = new int[logic.TotalCells];
            const int color = 4;
            const int colorBit = 1 << (color - 1);
            foreach (var shape in shapes)
            {
                Array.Clear(board.Cells);
                foreach (var (row, col) in shape)
                    board.Set(row, col, color);
                var first = shape[1];
                var second = shape[4];
                var firstIndex = logic.RowStart(first.Item1) + first.Item2;
                var secondIndex = logic.RowStart(second.Item1) + second.Item2;
                board.Cells[firstIndex] = board.Cells[secondIndex] = 0;
                var state = logic.StateHash();
                logic.GetSpecialHints(board.Cells, hints);
                Assert(hints[firstIndex] == colorBit && hints[secondIndex] == colorBit,
                    $"missing hint on a four-ball shape starting at {shape[0]} and ending at {shape[5]}");
                Assert(logic.StateHash() == state, "hint scan changed the board");
                var summary = new object[] { player, 0 };
                Assert((int)Call(logic, "ScanSpecial", summary) == 0, "a partial shape triggered a clear");
                board.Cells[firstIndex] = color;
                logic.GetSpecialHints(board.Cells, hints);
                Assert(hints[firstIndex] == 0 && hints[secondIndex] == colorBit, "five-ball shape must hint its one empty cell");
                board.Cells[secondIndex] = color;
                Assert((int)Call(logic, "ScanSpecial", summary) == colorBit, "hinted placement did not complete its shape");
                logic.GetSpecialHints(board.Cells, hints);
                Assert(hints[firstIndex] == 0 && hints[secondIndex] == 0, "an occupied cell still shows a hint");
            }
        });
        Test("special hints use only unblocked settled pieces and retain multiple colors", () =>
        {
            var logic = New();
            var player = logic.Players[0];
            var board = player.Board;
            var hints = new int[logic.TotalCells];
            Array.Fill(player.Tri.Colors, 1);
            for (int col = 1; col <= 3; col++)
                board.Set(0, col, 1);
            logic.GetSpecialHints(board.Cells, hints);
            Assert(Array.TrueForAll(hints, mask => mask == 0), "falling pieces contributed to a three-ball partial shape");
            board.Set(0, 4, 1);
            board.Set(0, 0, 2);
            board.Set(0, 6, 2);
            logic.GetSpecialHints(board.Cells, hints);
            Assert(hints[5] == 0, "opposite colors should block the horizontal hints");

            Array.Clear(board.Cells);
            for (int col = 0; col < 5; col++)
                board.Set(0, col, 1);
            foreach (var (row, col) in new[] { (1, 5), (2, 6), (3, 6), (4, 7), (5, 7) })
                board.Set(row, col, 2);
            logic.GetSpecialHints(board.Cells, hints);
            Assert(hints[5] == 3, "shared gap dropped a valid hint color");
        });
        Test("overlapping six-ball windows still count as a single line", () =>
        {
            var logic = New();
            var player = logic.Players[0];
            for (int col = 0; col < 8; col++)
                player.Board.Set(0, col, 1);
            var summary = new object[] { player, 0 };
            Assert((int)Call(logic, "ScanSpecial", summary) == 1 && (int)summary[1] == 1,
                "long line was counted once for each overlapping window");
        });
        Test("roll records a circular support path and crest contact", () =>
        {
            var logic = New(); var p = logic.Players[0];
            p.Board.Set(0, 2, 1); p.Board.Set(2, 2, 2);
            Call(logic, "BeginPresentation", p); Call(logic, "SettlePass", p);
            bool crest = false, roll = false;
            for (int i = 0; i < p.VisualEventCount; i++)
            {
                var e = p.VisualEvents[i];
                if (e.Color != 2) continue;
                if (e.Kind == SlVisualKind.Fall && e.ToY == Fix.FromDouble(1.5)) crest = true;
                if (e.Kind != SlVisualKind.Roll) continue;
                roll = true;
                var dx = e.FromX - e.PivotX; var dy = e.FromY - e.PivotY;
                Assert(Math.Abs((dx * dx + dy * dy).Raw - Fix.One.Raw) <= 4, "roll starts away from supporting circle");
                dx = e.ToX - e.PivotX; dy = e.ToY - e.PivotY;
                Assert(Math.Abs((dx * dx + dy * dy).Raw - Fix.One.Raw) <= 4, "roll ends inside supporting circle");
            }
            Assert(crest && roll, "missing crest/roll stages");
        });
        Test("rolling arc cannot pass through a neighboring ball", () =>
        {
            var logic = New(); var p = logic.Players[0];
            p.Board.Set(0, 2, 1); p.Board.Set(1, 3, 2);
            var args = new object[] { p.Board.Cells, logic.RowStart(0) + 2,
                Fix.FromInt(3), Fix.FromDouble(.5) + SixLineLogic.RowPitch,
                Fix.FromDouble(3.5), Fix.FromDouble(.5) };
            Assert(!(bool)Call(logic, "ArcFree", args), "roll crossed a side neighbor");
            p.Board.Set(1, 3, 0);
            Assert((bool)Call(logic, "ArcFree", args), "open rolling path rejected");
        });
        Test("chain presentation preserves piece identity and phase order", () =>
        {
            var logic = New(); var p = logic.Players[0];
            for (int c = 0; c < 6; c++) p.Board.Set(0, c, 1);
            for (int c = 0; c < 3; c++) { p.Board.Set(2, c, 2); p.Board.Set(4, c, 2); }
            Call(logic, "BeginPresentation", p); Call(logic, "SettleChains", p);
            int firstClearEnd = 0, secondClearStart = int.MaxValue; bool falling = false;
            var paths = new Dictionary<int, SlVisualEvent>();
            for (int i = 0; i < p.VisualEventCount; i++)
            {
                var e = p.VisualEvents[i];
                Assert(e.PieceId > 0 && e.DurationFrames > 0 && e.StartFrame + e.DurationFrames <= p.VisualEndFrame, "invalid event");
                if (paths.TryGetValue(e.PieceId, out var old))
                {
                    Assert(old.Kind != SlVisualKind.Clear && old.Color == e.Color, "identity recycled during chain");
                    Assert(old.StartFrame + old.DurationFrames <= e.StartFrame, "same piece has overlapping motions");
                    Assert(Math.Abs(old.ToX.Raw - e.FromX.Raw) <= 4 && Math.Abs(old.ToY.Raw - e.FromY.Raw) <= 4, "trajectory has discontinuity");
                }
                paths[e.PieceId] = e;
                if (e.Kind == SlVisualKind.Clear && e.Chain == 1) firstClearEnd = Math.Max(firstClearEnd, e.StartFrame + e.DurationFrames);
                if (e.Kind == SlVisualKind.Clear && e.Chain == 2) secondClearStart = Math.Min(secondClearStart, e.StartFrame);
                if (e.Kind == SlVisualKind.Fall)
                {
                    falling = true; Assert(e.StartFrame >= firstClearEnd, "fell before first clear completed");
                }
            }
            Assert(falling && secondClearStart > firstClearEnd, "chain collapsed into one visual step");
        });
        Test("settlement blocks new input until fixed logical frame window ends", () =>
        {
            var logic = New(); var p = logic.Players[0];
            p.Tri.X = Fix.Zero; p.Tri.Y = Fix.Zero; p.Tri.State = SixLineLogic.PieceState.Resting; p.RestEndFrame = 0;
            var sequence = p.SeqPos; logic.Tick(1, null);
            Assert(p.Tri.State == SixLineLogic.PieceState.None && p.SeqPos == sequence, "spawned during settlement");
            var ready = p.ResolveUntilFrame;
            Assert(ready == 1 + p.VisualEndFrame + 2, "spawn no longer waits for the last visual track");
            logic.Tick(ready - 1, new List<SlInput> { new SlInput { PlayerIndex = 0, OpType = SlOp.RotateCW } });
            Assert(p.Tri.State == SixLineLogic.PieceState.None && p.SeqPos == sequence, "input consumed by hidden next piece");
            logic.Tick(ready, null);
            Assert(p.Tri.State == SixLineLogic.PieceState.Falling && p.SeqPos == sequence + 3, "new piece did not spawn after window");
        });
        Test("short touch and keyboard presses survive until one logic tick", () =>
        {
            var logic = New();
            var touch = new SlTouchInput(0);
            var driver = new SlLocalDriver(logic);
            driver.RegisterInput(touch);
            driver.RegisterInput(new SlKeyboardInput(1));
            UnityEngine.Time.realtimeSinceStartupAsDouble = 0;
            driver.MyUpdate(0, 0);
            var touchTri = logic.Players[0].Tri;
            var keyTri = logic.Players[1].Tri;
            var initialX = touchTri.X;
            var initialY = touchTri.Y;
            touch.Press(SlOp.MoveLeft);
            touch.Release(SlOp.MoveLeft);
            touch.Press(SlOp.FastDrop);
            touch.Release(SlOp.FastDrop);
            UnityEngine.Input.Down.Add(UnityEngine.KeyCode.RightArrow);
            UnityEngine.Input.Down.Add(UnityEngine.KeyCode.DownArrow);
            UnityEngine.Time.realtimeSinceStartupAsDouble = .01;
            driver.MyUpdate(.01f, .01f);
            UnityEngine.Input.Down.Clear();
            Assert(driver.CurFrameId == 0, "test press did not precede the logic frame");
            UnityEngine.Time.realtimeSinceStartupAsDouble = .065;
            driver.MyUpdate(.055f, .055f);
            Assert(touchTri.X == initialX - logic.MoveSpeed && keyTri.X == initialX + logic.MoveSpeed, "short movement was lost");
            Assert(touchTri.Y == initialY - logic.FastFallSpeed && keyTri.Y == touchTri.Y, "short boost was lost");
            UnityEngine.Time.realtimeSinceStartupAsDouble = .12;
            driver.MyUpdate(.055f, .055f);
            Assert(touchTri.X == initialX - logic.MoveSpeed && keyTri.X == initialX + logic.MoveSpeed, "short movement repeated");
            Assert(touchTri.Y == initialY - logic.FastFallSpeed - logic.SlowFallSpeed && keyTri.Y == touchTri.Y, "short boost repeated");
            driver.Dispose();
        });
        Test("driver catch-up holds input and consumes rotation once",()=>{
            var logic=New();var touch=new SlTouchInput(0);var driver=new SlLocalDriver(logic);
            driver.RegisterInput(touch);UnityEngine.Time.realtimeSinceStartupAsDouble=0;
            touch.Press(SlOp.MoveLeft);touch.Press(SlOp.RotateCW);driver.MyUpdate(0,0);
            UnityEngine.Time.realtimeSinceStartupAsDouble=.16;driver.MyUpdate(.16f,.16f);
            Assert(driver.CurFrameId==3&&logic.Players[0].Tri.Rotation==1,"edge repeated during catch-up");
            Assert(logic.Players[0].Tri.X==Fix.FromDouble(3.25),"held input lost on catch-up");
            touch.Release(SlOp.MoveLeft);UnityEngine.Time.realtimeSinceStartupAsDouble=.32;driver.MyUpdate(.16f,.16f);
            Assert(logic.Players[0].Tri.X==Fix.FromDouble(3.25),"released input still held");
            driver.Pause();touch.Press(SlOp.MoveRight);driver.MyUpdate(1,1);driver.Resume();
            UnityEngine.Time.realtimeSinceStartupAsDouble=100;driver.MyUpdate(1,1);
            Assert(driver.CurFrameId==6,"resumed into catch-up");
            UnityEngine.Application.isFocused=false;driver.MyUpdate(1,1);
            UnityEngine.Application.isFocused=true;UnityEngine.Time.realtimeSinceStartupAsDouble=200;driver.MyUpdate(1,1);
            UnityEngine.Time.realtimeSinceStartupAsDouble=200.06;driver.MyUpdate(.06f,.06f);
            Assert(driver.CurFrameId==7&&logic.Players[0].Tri.X==Fix.FromDouble(3.25),"focus loss retained touch input");
            driver.Dispose();Assert(!CoreMgr.Update.Registered.Contains(driver),"driver remained registered");
        });
        Test("ready countdown blocks early input and caps foreground catch-up", () =>
        {
            var logic = New();
            var touch = new SlTouchInput(0);
            var driver = new SlLocalDriver(logic, 6);
            driver.RegisterInput(touch);
            var triangle = logic.Players[0].Tri;
            var before = triangle.Y;
            UnityEngine.Time.realtimeSinceStartupAsDouble = 0;
            driver.MyUpdate(0, 0);
            touch.Press(SlOp.RotateCW);
            UnityEngine.Time.realtimeSinceStartupAsDouble = 1;
            driver.MyUpdate(1, 1);
            Assert(driver.ReadyFramesRemaining == 2 && driver.CurFrameId == 0 && triangle.Y == before,
                "stalled update skipped the ready countdown");
            UnityEngine.Time.realtimeSinceStartupAsDouble = 1.101;
            driver.MyUpdate(.101f, .101f);
            Assert(driver.ReadyFramesRemaining == 0 && driver.CurFrameId == 0, "countdown advanced gameplay");
            UnityEngine.Time.realtimeSinceStartupAsDouble = 2;
            driver.MyUpdate(.899f, .899f);
            Assert(driver.CurFrameId == 4 && triangle.Rotation == 0 && triangle.Y == before - logic.SlowFallSpeed * Fix.FromInt(4),
                "catch-up exceeded the budget or replayed ready input");
            driver.Dispose();
        });
        Test("driver terminal frame stops catch-up while render continues",()=>{
            var logic=New();logic.Players[0].Board.Set(logic.Rows-1,0,1);
            var driver=new SlLocalDriver(logic);float dt=0;driver.OnRenderFrame+=(a,d)=>dt=d;
            UnityEngine.Time.realtimeSinceStartupAsDouble=0;driver.MyUpdate(0,0);
            UnityEngine.Time.realtimeSinceStartupAsDouble=1;driver.MyUpdate(1,1);
            Assert(logic.GameOver&&driver.CurFrameId==1,"terminal overrun");
            driver.MyUpdate(.05f,.05f);Assert(dt==.05f,"terminal animations frozen");driver.Dispose();
        });
        Test("keyboard players have independent bindings",()=>{
            var p0=new SlKeyboardInput(0);var p1=new SlKeyboardInput(1);var list=new List<SlInput>();
            UnityEngine.Input.Held.Add(UnityEngine.KeyCode.A);UnityEngine.Input.Held.Add(UnityEngine.KeyCode.DownArrow);
            UnityEngine.Input.Down.Add(UnityEngine.KeyCode.E);p0.Collect(list);p0.CollectHeld(list);p1.Collect(list);p1.CollectHeld(list);
            Assert(list.Count==3&&list[0].PlayerIndex==0&&list[0].OpType==SlOp.RotateCW
                &&list[1].PlayerIndex==0&&list[1].OpType==SlOp.MoveLeft
                &&list[2].PlayerIndex==1&&list[2].OpType==SlOp.FastDrop,"key bindings interfere");
            UnityEngine.Input.Held.Clear();UnityEngine.Input.Down.Clear();
        });
        Test("steady, locking and garbage delivery ticks allocate zero",()=>{
            var l=New();var inputs=new List<SlInput>(8);
            for(int n=0;n<100;n++) {Reset(l);l.Tick(n,null);}
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int n=0;n<10000;n++){Reset(l);l.Tick(n,null);}
            Assert(GC.GetAllocatedBytesForCurrentThread()==before,"steady tick GC");
            for(int n=0;n<100;n++) {Reset(l);SetupLock(l);l.Tick(n,null);}
            before=GC.GetAllocatedBytesForCurrentThread();
            for(int n=0;n<10000;n++){Reset(l);SetupLock(l);l.Tick(n,null);}
            Assert(GC.GetAllocatedBytesForCurrentThread()==before,"lock tick GC");
            for (int n = 0; n < 100; n++) { SetupGarbage(l, n); l.Tick(n, null); }
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int n = 0; n < 10000; n++) { SetupGarbage(l, n); l.Tick(n, null); }
            Assert(GC.GetAllocatedBytesForCurrentThread() == before, "garbage delivery allocated");
        });
    }
    static void MakeResting(SixLineLogic.Player player)
    {
        player.Tri.State = SixLineLogic.PieceState.Resting;
        player.Tri.X = Fix.Zero;
        player.Tri.Y = Fix.Zero;
        player.RestEndFrame = 0;
    }

    static void SetupGarbage(SixLineLogic logic, int frame)
    {
        Reset(logic);
        foreach (var player in logic.Players)
        {
            player.Tri.State = SixLineLogic.PieceState.None;
            player.GarbageReadyFrame = frame;
            player.GarbageWarningUntilFrame = frame;
            player.PendingGarbage = 3;
        }
    }

    static void Reset(SixLineLogic l){foreach(var p in l.Players){Array.Clear(p.Board.Cells);p.Tri.State=SixLineLogic.PieceState.Falling;p.Tri.Y=Fix.FromInt(l.Rows);p.Overflow=false;p.PendingGarbage=0;}}
    static void SetupLock(SixLineLogic l){foreach(var p in l.Players){p.Tri.State=SixLineLogic.PieceState.Resting;p.Tri.X=Fix.Zero;p.Tri.Y=Fix.Zero;p.RestEndFrame=0;p.PendingGarbage=3;for(int c=0;c<3;c++)p.Tri.Colors[c]=1;for(int c=3;c<6;c++)p.Board.Set(0,c,1);}}
}
