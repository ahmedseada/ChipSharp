#undef assert
#ifdef NDEBUG
#define assert(x) ((void)0)
#else
#ifdef __cplusplus
extern "C"
#endif
__attribute__((noreturn)) void chipsharp_ot_assert(const char *file, int line);
#define assert(x) ((x) ? (void)0 : chipsharp_ot_assert(__FILE__, __LINE__))
#endif
