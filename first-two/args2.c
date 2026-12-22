typedef unsigned char u8;
#define A8(p) u8 p##0, u8 p##1, u8 p##2, u8 p##3, u8 p##4, u8 p##5, u8 p##6, u8 p##7
#define V8 *p, *p, *p, *p, *p, *p, *p, *p
u8 f(A8(a), A8(b), A8(c), A8(d), A8(e), A8(g));
u8 call(volatile u8 *p) { return f(V8, V8, V8, V8, V8, V8); }
