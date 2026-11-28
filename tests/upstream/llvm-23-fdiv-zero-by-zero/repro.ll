; LLVM 23.1.6 (release/23.x, 5b10d2d74929): InstCombine folds 0.0 / x to copysign(0.0, x) when x is never NaN
; and the quotient is an fmul's operand, also when x may be 0, where 0.0 / 0.0 is NaN.
;
;   clang -O2 -S -emit-llvm repro.ll -o -      (the first InstCombinePass makes the change: -mllvm -print-changed)
;
; f(0, 3.0) must be NaN. LLVM 23.1.6 gives:
;   %q = tail call double @llvm.copysign.f64(double 0.000000e+00, double %d)
;   %r = fmul double %y, %q                    ; f(0, 3.0) = 0.0
; and for the unsigned conversion (never negative) the division is gone:
;   %r = fmul float %y, 0.000000e+00           ; g(0, 3.0) = 0.0
; clang 22.1.8 keeps the fdiv. main (bcb4e7d061ac, PR #202482) has the fix.

define double @f(i32 %i, double %y) {
  %d = sitofp i32 %i to double
  %q = fdiv double 0.000000e+00, %d
  %r = fmul double %q, %y
  ret double %r
}

define float @g(i32 %i, float %y) {
  %d = uitofp i32 %i to float
  %q = fdiv float 0.000000e+00, %d
  %r = fmul float %q, %y
  ret float %r
}
