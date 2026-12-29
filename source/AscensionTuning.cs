using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Helpers;

namespace TerraSpire;

/// <summary>Native N8/N9 thresholds; all inputs are unscaled base values.</summary>
internal static class AscensionTuning
{
    internal static bool Tough=>AscensionHelper.HasAscension(AscensionLevel.ToughEnemies);
    internal static bool Deadly=>AscensionHelper.HasAscension(AscensionLevel.DeadlyEnemies);

    internal static int Hp(TerraMonster monster,int value)
    {
        if(!Tough)return value;
        return (monster,value) switch
        {
            (Zombie or ArmedZombie or RaincoatZombie,44)=>47,
            (SlimedZombie,34)=>36,
            (DemonEye,38)=>41,
            (Harpy,86)=>91,(Harpy,64)=>68,
            (Hornet or GoblinSorcerer or CursedSkull or WanderingEyeFish,44)=>47,
            (ZombieMerman or UndeadMiner,128)=>136,(ZombieMerman,64)=>68,
            (HellBat or FlyingFish,28)=>30,
            (Demon,132)=>140,(DemonScythe,20)=>22,
            (BloodZombie,92)=>98,(BloodZombie,66)=>70,
            (Drippler,56)=>60,
            (AngryDandelion,42)=>45,(AngryDandelion,50)=>53,
            (GraniteGolem,120)=>128,
            (Crawdad or GiantShelly,116)=>124,
            (BoneSerpent,134)=>142,
            (Antlion,42)=>45,(AntlionCharger,76)=>81,
            (ManEater,68)=>72,
            (FireImp,58)=>62,(FireImp,110)=>118,
            (DarkCaster,68)=>73,
            (EaterSegment,40)=>44,(EaterSegment,5)=>5,
            (Brain,110)=>120,(Creeper,33)=>39,
            (Skeletron,175)=>186,(SkeletronHand,42)=>45,
            (QueenBee,165)=>180,(QueenBee,175)=>190,(QueenBee,150)=>165,(HoneyBee,22)=>24,(HoneySac,18)=>20,
            (WallOfFlesh,300)=>325,(WallEye,45)=>45,(Hungry,28)=>28,
            // Safe behavior for future encounter-specific HP overrides.
            _=>(int)Math.Ceiling(value*1.06m)
        };
    }

    internal static int Damage(TerraMonster monster,string move,int value)
    {
        if(!Deadly||value<=0)return value;
        int gain=monster switch
        {
            Zombie or ArmedZombie or RaincoatZombie or SlimedZombie=>value>=16?2:1,
            DemonEye=>move=="RUSH"?2:1,
            Harpy=>value>=12?2:1,
            Hornet or HellBat or FlyingFish or WanderingEyeFish=>value>=14?2:1,
            ZombieMerman or UndeadMiner=>value>=24?3:value>=14?2:1,
            Crawdad or GiantShelly=>value>=26?3:value>=12?2:1,
            GoblinSorcerer or CursedSkull=>value>=14?2:1,
            Demon=>move is "CHARGE" or "SICKLES" or "RAM"?2:1,
            BloodZombie=>2,
            Drippler=>value>=12?2:1,
            EaterSegment=>1,
            QueenBee=>1,
            HoneyBee=>1,
            HoneySac=>0,
            WallEye=>0,
            WallOfFlesh=>0,
            Hungry=>0,
            Creeper=>1,
            Brain=>move=="TEAR"?1:2,
            Skeletron=>1,
            SkeletronHand=>1,
            AngryDandelion=>value==2?0:1,
            GraniteGolem=>value>=26?3:2,
            BoneSerpent=>value>=12?2:1,
            Antlion=>1,
            AntlionCharger=>move=="RAM"?2:1,
            ManEater=>value>=16?2:1,
            FireImp or DarkCaster=>1,
            _=>1
        };
        return value+gain;
    }

    internal static int WormDamage(bool head,bool heavy)
    {
        int value=head?(heavy?10:6):(heavy?4:2);
        return Deadly&&(head||heavy)?value+1:value;
    }

    internal static int Block(TerraMonster monster,int value)
    {
        if(value<=0)return value;
        if(Tough&&monster is GraniteGolem or Crawdad or GiantShelly)return value+2;
        if(!Deadly)return value;
        return monster is SkeletronHand or QueenBee?value+2:value+1;
    }
    internal static int RaincoatTransferLimit=>Deadly?11:10;
}
