/* clang 23.1.6 -O2 -S -emit-llvm repro.c: repro is copysign(0.0, (double)i) * y and repro_unsigned is y * 0.0,
   so repro(0, 3.0) and repro_unsigned(0, 3.0f) are 0 instead of NaN. clang 22.1.8 keeps the divisions. */
double repro(int i, double y) { return (0.0 / (double)i) * y; }
float repro_unsigned(unsigned i, float y) { return (0.0f / (float)i) * y; }
