namespace BasaltBE.Protocol.Enums;

public enum LevelEvent {
    ParticlesDestroyBlock = 2001,
    ParticlesCropGrowth = 2005,
    ParticlesHugeExplosion = 2025,
    ParticleBubble = 0x4000 | 1,
    ParticleWaterWake = 0x4000 | 27,
    StartBlockCracking = 3600,
    StopBlockCracking = 3601,
    UpdateBlockCracking = 3602,
    ParticlesWindExplosion = 3614
}
