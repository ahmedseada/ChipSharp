target triple = "avr"
declare void @sink(i32, i16) nounwind
define void @tm(i32 %x, i16 %h, i16 %y, i1 %c) nounwind {
entry:
  %z = zext i16 %h to i32
  %s = shl nuw i32 %z, 16
  br i1 %c, label %a, label %b
a:
  %k = or disjoint i32 %s, 1488
  %r = add i32 %x, %k
  tail call void @sink(i32 %r, i16 %h)
  ret void
b:
  %zy = zext i16 %y to i32
  %k2 = or disjoint i32 %s, %zy
  %r2 = add i32 %x, %k2
  tail call void @sink(i32 %r2, i16 %h)
  ret void
}
