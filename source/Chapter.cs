using BaseLib.Abstracts;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Entities.Encounters;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;

namespace TerraSpire;

public sealed class TerraAct : CustomActModel
{
    public TerraAct() : base(2, false)
    {
        TLoc.Put("acts", Id.Entry + ".title", "泰拉大陆");
        TLoc.Put("acts", Id.Entry + ".description", "你仿佛踏入了一片全新的空间……");
    }
    protected override int NumberOfWeakEncounters => 2;
    protected override string CustomMapTopBgPath => ModelDb.Act<Hive>().MapTopBgPath;
    protected override string CustomMapMidBgPath => ModelDb.Act<Hive>().MapMidBgPath;
    protected override string CustomMapBotBgPath => ModelDb.Act<Hive>().MapBotBgPath;
    public override Godot.Color MapBgColor => new(0.618f, 0.657f, 0.559f, 1f);
    public override Godot.Color MapTraveledColor => new(0.085f, 0.130f, 0.080f, 1f);
    public override Godot.Color MapUntraveledColor => new(0.225f, 0.305f, 0.215f, 1f);
    protected override string CustomRestSiteBackgroundPath => ModelDb.Act<Hive>().RestSiteBackgroundPath;
    public override string[] BgMusicOptions => ModelDb.Act<Hive>().BgMusicOptions;
    public override string[] MusicBankPaths => ModelDb.Act<Hive>().MusicBankPaths;
    protected override string CustomBackgroundScenePath => ModelDb.Act<Hive>().BackgroundScenePath;
    protected override BackgroundAssets CustomGenerateBackgroundAssets(Rng rng) => new("hive", rng);
    public override IEnumerable<EventModel> AllEvents =>
        new EventModel[]
        {
            ModelDb.Event<GoblinWorkshop>(), ModelDb.Event<LifeCrystal>(), ModelDb.Event<HellBridge>(),
            ModelDb.Event<ShimmerPool>(), ModelDb.Event<EvilOrb>(), ModelDb.Event<TravelingMerchant>(),
            ModelDb.Event<DemonAltar>(), ModelDb.Event<DungeonOldManEvent>()
        }.Concat(ModelDb.Act<Hive>().AllEvents).DistinctBy(e=>e.Id);
    public override IEnumerable<EncounterModel> GenerateAllEncounters() =>
    [
        ModelDb.Encounter<ForestNight>(),ModelDb.Encounter<SlimeFootsteps>(),
        ModelDb.Encounter<ForestHarpies>(),ModelDb.Encounter<ImpTrail>(),
        ModelDb.Encounter<TwinMiners>(),ModelDb.Encounter<HellBats>(),ModelDb.Encounter<BoneSerpentEncounter>(),
        ModelDb.Encounter<DemonSwarm>(),ModelDb.Encounter<Meadow>(),ModelDb.Encounter<ZombieHorde>(),
        ModelDb.Encounter<BloodHunt>(),ModelDb.Encounter<BloodWater>(),
        ModelDb.Encounter<HornetMine>(),ModelDb.Encounter<DungeonHex>(),
        ModelDb.Encounter<EaterEncounter>(),ModelDb.Encounter<BrainEncounter>(),
        ModelDb.Encounter<QueenEncounter>(),ModelDb.Encounter<WallEncounter>()
    ];
}

public abstract class TerraEncounter : CustomEncounterModel
{
    protected TerraEncounter(RoomType type = RoomType.Monster) : base(type, false)
    {
        TLoc.Put("encounters",Id.Entry+".title",GetType().Name switch
        {
            nameof(Meadow)=>"迎风草甸",nameof(ImpTrail)=>"火印",
            nameof(ForestNight)=>"森林夜巡",nameof(ForestHarpies)=>"高空盘旋",nameof(ForestEyes)=>"雨幕突袭",
            nameof(MineAmbush)=>"血岸潜伏者",nameof(HornetMine)=>"藤蔓毒刺",nameof(JungleCrossfire)=>"风暴羽幕",
            nameof(TwinMiners)=>"岩壳苏醒",nameof(HellBats)=>"洞底巨钳",nameof(DemonSwarm)=>"地狱深渊",
            nameof(HellMine)=>"凝火者",nameof(EaterEncounter)=>"世界吞噬者",nameof(BrainEncounter)=>"克苏鲁之脑",
            nameof(BloodMoonWeak)=>"血月逼近",nameof(WindyWeak)=>"风中的种子",nameof(BoneSerpentEncounter)=>"熔岩骨蟒",
            nameof(SandAmbush)=>"地下沙暴",nameof(DungeonHex)=>"地牢禁制",nameof(BloodHunt)=>"血月猎杀",
            nameof(SkeletronEncounter)=>"骷髅王",nameof(QueenEncounter)=>"蜂王",nameof(WallEncounter)=>"血肉墙",
            nameof(SlimeFootsteps)=>"雨夜尸变",nameof(ZombieHorde)=>"断肢尸潮",nameof(BloodWater)=>"血潮水岸",
            nameof(CrystalGuardEncounter)=>"水晶守卫",_=>"泰拉遭遇"
        });
    }
    public override string BossNodePath=>ModelDb.Encounter<KnowledgeDemonBoss>().BossNodePath;
    // The top bar requires CompressedTexture2D; use native UI symbols here.
    // The actual map boss node is replaced with the original Terraria sprite.
    public override string? CustomRunHistoryIconPath=>MegaCrit.Sts2.Core.Helpers.ImageHelper.GetRoomIconPath(
        RoomType==RoomType.Boss?MegaCrit.Sts2.Core.Map.MapPointType.Elite:MegaCrit.Sts2.Core.Map.MapPointType.Monster,
        RoomType==RoomType.Boss?RoomType.Elite:RoomType,null);
    public override string? CustomRunHistoryIconOutlinePath=>MegaCrit.Sts2.Core.Helpers.ImageHelper.GetRoomIconOutlinePath(
        RoomType==RoomType.Boss?MegaCrit.Sts2.Core.Map.MapPointType.Elite:MegaCrit.Sts2.Core.Map.MapPointType.Monster,
        RoomType==RoomType.Boss?RoomType.Elite:RoomType,null);
    public override bool IsValidForAct(ActModel act) => act is TerraAct;
    // Stable native tags are reused only within this independent encounter pool.
    public override IEnumerable<EncounterTag> Tags=>this switch
    {
        HornetMine or JungleCrossfire=>[EncounterTag.Workers],
        DemonSwarm or HellMine=>[EncounterTag.Slugs],
        MineAmbush or TwinMiners or HellBats=>[EncounterTag.Chomper],
        _=>Array.Empty<EncounterTag>()
    };
    public override bool HasScene => false;
    public override float GetCameraScaling() => .95f;
    protected abstract (MonsterModel monster, int start, int hp)[] Lineup();
    public override IEnumerable<MonsterModel> AllPossibleMonsters => Lineup().Select(x => x.monster);
    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
    {
        return Lineup().Select((x, index) =>
        {
            var monster = (TerraMonster)x.monster.ToMutable();
            monster.Start = x.start;
            monster.PositionIndex = index;
            monster.HpOverride = x.hp;
            return ((MonsterModel)monster, (string?)null);
        }).ToList();
    }
    protected static (MonsterModel, int, int) M<T>(int start = 0, int hp = 0) where T : MonsterModel => (ModelDb.Monster<T>(), start, hp);
}

public sealed class ForestNight : TerraEncounter
{
    public override bool IsWeak => true;
    protected override (MonsterModel, int, int)[] Lineup() => [M<Zombie>(), M<DemonEye>()];
}
public sealed class ForestHarpies : TerraEncounter
{
    public override bool IsWeak => true;
    protected override (MonsterModel, int, int)[] Lineup() => [M<Harpy>()];
}
public sealed class ForestEyes : TerraEncounter
{
    public override bool IsWeak => true;
    protected override (MonsterModel, int, int)[] Lineup() => [M<FlyingFish>(),M<FlyingFish>(),M<FlyingFish>()];
}
public sealed class MineAmbush : TerraEncounter
{
    protected override (MonsterModel, int, int)[] Lineup() => [M<ZombieMerman>()];
}
public sealed class HornetMine : TerraEncounter
{
    protected override (MonsterModel, int, int)[] Lineup() => [M<Hornet>(), M<ManEater>()];
}
public sealed class JungleCrossfire : TerraEncounter
{
    protected override (MonsterModel, int, int)[] Lineup() => [M<Harpy>(0,64),M<AngryDandelion>(0,50)];
}
public sealed class TwinMiners : TerraEncounter
{
    protected override (MonsterModel, int, int)[] Lineup() => [M<GraniteGolem>()];
}
public sealed class HellBats : TerraEncounter
{
    protected override (MonsterModel, int, int)[] Lineup() => [M<Crawdad>()];
}
public sealed class DemonSwarm : TerraEncounter
{
    public override IEnumerable<MonsterModel> AllPossibleMonsters=>[ModelDb.Monster<Demon>(),ModelDb.Monster<DemonScythe>()];
    protected override (MonsterModel, int, int)[] Lineup() => [M<Demon>()];
}
public sealed class HellMine : TerraEncounter
{
    protected override (MonsterModel, int, int)[] Lineup() => [M<FireImp>(0,110)];
}
public sealed class BloodMoonWeak:TerraEncounter
{
    public override bool IsWeak=>true;
    protected override (MonsterModel,int,int)[] Lineup()=>[M<BloodZombie>()];
}
public sealed class WindyWeak:TerraEncounter
{
    public override bool IsWeak=>true;
    protected override (MonsterModel,int,int)[] Lineup()=>[M<AngryDandelion>(),M<DemonEye>()];
}
public sealed class BoneSerpentEncounter:TerraEncounter
{
    protected override (MonsterModel,int,int)[] Lineup()=>[M<BoneSerpent>()];
}
public sealed class SandAmbush:TerraEncounter
{
    protected override (MonsterModel,int,int)[] Lineup()=>[M<Antlion>(),M<AntlionCharger>()];
}
public sealed class DungeonHex:TerraEncounter
{
    protected override (MonsterModel,int,int)[] Lineup()=>[M<DarkCaster>(),M<GoblinSorcerer>()];
}
public sealed class BloodHunt:TerraEncounter
{
    public override IEnumerable<MonsterModel> AllPossibleMonsters=>base.AllPossibleMonsters.Append(ModelDb.Monster<DemonEye>());
    protected override (MonsterModel,int,int)[] Lineup()=>[M<BloodZombie>(),M<Drippler>()];
}
public sealed class BloodWater:TerraEncounter
{
    protected override (MonsterModel,int,int)[] Lineup()=>[M<ZombieMerman>(),M<WanderingEyeFish>()];
}
public sealed class EaterEncounter : TerraEncounter
{
    public EaterEncounter() : base(RoomType.Elite) { }
    protected override (MonsterModel, int, int)[] Lineup() =>
        [M<EaterSegment>(0,40),M<EaterSegment>(0,40),M<EaterSegment>(0,40),
         M<EaterSegment>(0,40),M<EaterSegment>(0,40)];
}
public sealed class BrainEncounter : TerraEncounter
{
    public BrainEncounter() : base(RoomType.Elite) { }
    protected override (MonsterModel, int, int)[] Lineup() => [M<Creeper>(), M<Creeper>(1), M<Creeper>(2), M<Brain>()];
}
public sealed class SkeletronEncounter : TerraEncounter
{
    public SkeletronEncounter() : base(RoomType.Elite) { }
    protected override (MonsterModel, int, int)[] Lineup() => [M<Skeletron>(), M<SkeletronHand>(), M<SkeletronHand>(1)];
}
public sealed class WallEncounter : TerraEncounter
{
    public WallEncounter() : base(RoomType.Boss) { }
    protected override (MonsterModel, int, int)[] Lineup() =>
        [M<WallOfFlesh>(),M<WallEye>(),M<WallEye>(1),M<Hungry>(1)];
}
public sealed class QueenEncounter : TerraEncounter
{
    public QueenEncounter() : base(RoomType.Elite) { }
    public override IEnumerable<MonsterModel> AllPossibleMonsters => [ModelDb.Monster<QueenBee>(), ModelDb.Monster<HoneyBee>(), ModelDb.Monster<HoneySac>()];
    protected override (MonsterModel, int, int)[] Lineup() => [M<QueenBee>()];
}
public sealed class SlimeFootsteps:TerraEncounter
{
    public override bool IsWeak=>true;
    protected override (MonsterModel,int,int)[] Lineup()=>[M<SlimedZombie>(),M<RaincoatZombie>()];
}
public sealed class ZombieHorde:TerraEncounter
{
    protected override (MonsterModel,int,int)[] Lineup()=>[M<ArmedZombie>(),M<Zombie>(1),M<SlimedZombie>(1)];
}
public sealed class ImpTrail:TerraEncounter
{
    public override bool IsWeak=>true;
    protected override (MonsterModel,int,int)[] Lineup()=>[M<FireImp>()];
}
public sealed class Meadow:TerraEncounter
{
    protected override (MonsterModel,int,int)[] Lineup()=>[M<AngryDandelion>(),M<AngryDandelion>()];
}
public sealed class CrystalGuardEncounter : TerraEncounter
{
    public override IEnumerable<MonsterModel> AllPossibleMonsters =>
        [ModelDb.Monster<Zombie>(), ModelDb.Monster<DemonEye>(),
         ModelDb.Monster<SlimedZombie>(), ModelDb.Monster<RaincoatZombie>(),
         ModelDb.Monster<Harpy>(), ModelDb.Monster<FireImp>()];

    private static (MonsterModel, int, int)[] MonstersOf(Type weakType) =>
        weakType == typeof(ForestNight) ? [M<Zombie>(), M<DemonEye>()] :
        weakType == typeof(SlimeFootsteps) ? [M<SlimedZombie>(), M<RaincoatZombie>()] :
        weakType == typeof(ForestHarpies) ? [M<Harpy>()] :
        [M<FireImp>()];

    protected override (MonsterModel, int, int)[] Lineup()
    {
        Type[] groupWeak = [typeof(ForestNight), typeof(SlimeFootsteps)];
        Type[] soloWeak = [typeof(ForestHarpies), typeof(ImpTrail)];
        Type[] allWeak = [typeof(ForestNight), typeof(SlimeFootsteps), typeof(ForestHarpies), typeof(ImpTrail)];

        var reserved = new HashSet<Type>();
        var run = Game.Run;
        if (run?.Act is TerraAct terraAct)
        {
            var rooms = terraAct.GetRoomsDebug();
            foreach (var enc in rooms.normalEncounters)
                if (enc.IsWeak) reserved.Add(enc.GetType());
        }

        var rng = new Rng((run?.Rng.Seed ?? 12345UL) ^ 0x43525953UL);
        var available = allWeak.Where(t => !reserved.Contains(t)).ToList();

        List<Type> chosen;
        if (available.Count >= 2)
        {
            var pickGroup = available.Where(t => groupWeak.Contains(t)).ToList();
            var pickSolo = available.Where(t => soloWeak.Contains(t)).ToList();
            chosen = pickGroup.Count > 0 && pickSolo.Count > 0
                ? [rng.NextItem(pickGroup)!, rng.NextItem(pickSolo)!]
                : [available[0], available[1]];
        }
        else if (available.Count == 1)
        {
            var first = available[0];
            var secondPool = groupWeak.Contains(first) ? soloWeak : groupWeak;
            chosen = [first, rng.NextItem(secondPool)!];
        }
        else
        {
            chosen = [rng.NextItem(groupWeak)!, rng.NextItem(soloWeak)!];
        }

        // Always place solo weak monsters (Harpy / FireImp) in front (slot 0, acting first)!
        chosen = chosen.OrderBy(t => soloWeak.Contains(t) ? 0 : 1).ToList();
        return [.. MonstersOf(chosen[0]), .. MonstersOf(chosen[1])];
    }
}
