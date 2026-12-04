namespace BasaltBE.Protocol.Enums;

public enum LevelEvent {
    ParticlesDestroyBlock = 2001,
    ParticlesPotionSplash = 2002,
    ParticlesCropGrowth = 2005,
    ParticlesDestroyBlockNoSound = 2021,
    ParticlesHugeExplosion = 2025,
    ParticleBubble = 0x4000 | 1,
    ParticleWaterWake = 0x4000 | 27,
    ParticleMobSpell = 0x4000 | (int)ParticleType.MobSpell,
    StartRain = 3001,
    StartThunder = 3002,
    StopRain = 3003,
    StopThunder = 3004,
    CauldronExplode = 3501,
    CauldronFillPotion = 3504,
    CauldronTakePotion = 3505,
    CauldronFillWater = 3506,
    StartBlockCracking = 3600,
    StopBlockCracking = 3601,
    UpdateBlockCracking = 3602,
    ParticlesWindExplosion = 3614
}
