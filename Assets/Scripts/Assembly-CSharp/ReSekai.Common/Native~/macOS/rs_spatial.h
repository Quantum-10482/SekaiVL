// Headphone spatial audio for the mix (rs_spatial.c): the two channels become two virtual speakers, rendered binaurally by
// Apple's AUSpatialMixer. Only what the device plays goes through it; analyzers, recordings and exports keep the plain stereo.
#pragma once
#include <stdint.h>

/* The output stage, on the device's (or the silent timer's) thread, after the mix and outside the mixer lock. Changes l and r
   in place; does nothing at all while spatial audio has never been switched on or has faded out after being switched off. */
void rs_spatial_process(float *l, float *r, int n, int rate);
