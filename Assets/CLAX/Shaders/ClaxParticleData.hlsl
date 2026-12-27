#ifndef CLAX_PARTICLE_DATA_INCLUDED
#define CLAX_PARTICLE_DATA_INCLUDED

#define CLAX_PARTICLES_PER_BANK 64
#define CLAX_PARTICLE_CAPACITY (2 * CLAX_PARTICLES_PER_BANK)

struct ClaxParticle
{
    float4 positionSize;
    float4 colorLive;
};

#endif