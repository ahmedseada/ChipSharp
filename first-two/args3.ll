target triple = "avr-unknown-unknown"
declare i8 @f([66 x i8])
define i8 @g(ptr %p, i8 %x) {
  %v = load [66 x i8], ptr %p, align 1
  %w = insertvalue [66 x i8] %v, i8 %x, 65
  %r = call i8 @f([66 x i8] %w)
  ret i8 %r
}
