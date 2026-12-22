struct big { unsigned char b[65]; };
__attribute__((noinline)) unsigned char last(struct big s) { return s.b[64]; }
unsigned char call(const struct big *p) { return last(*p); }
