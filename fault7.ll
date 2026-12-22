target datalayout = "e-P1-p:16:8-i8:8-i16:8-i32:8-i64:8-f32:8-f64:8-n8:16-a:8"
target triple = "avr-unknown-unknown-unknown"

define i32 @chipsharp_entry(ptr %Program_M, ptr addrspace(1) %tagged.i172.i.i, ptr addrspace(1) %flash.address.i173.i.i, ptr addrspace(1) %0) addrspace(1) {
entry:
  br label %IL_000f.i

IL_000f.i:                                        ; preds = %chipsharp.read.i32.exit189.i, %entry
  %flash.value.i165.i.i = load i8, ptr addrspace(1) null, align 1
  %flash.value.i174.i.i = load i8, ptr addrspace(1) %flash.address.i173.i.i, align 1
  %flash.value.i201.i.i = load i8, ptr addrspace(1) %0, align 1
  %flash.value.i210.i.i = load i8, ptr addrspace(1) %tagged.i172.i.i, align 1
  %t347.i.i = zext i16 1 to i32
  br label %flash.i255.4.i.i

flash.i255.4.i.i:                                 ; preds = %IL_02b5.i.i, %IL_000f.i
  %s.V_16.0329.i.i = phi i8 [ 0, %IL_000f.i ], [ %s.V_16.1.lcssa.i.i, %IL_02b5.i.i ]
  %flash.value.i258.4.i.i = load i32, ptr addrspace(1) null, align 1
  %t348.le.i.i = mul i32 %flash.value.i258.4.i.i, %t347.i.i
  %t380.not324.i.i = icmp eq i8 0, 0
  br i1 %t380.not324.i.i, label %IL_02b5.i.i, label %IL_029e.preheader.i.i

IL_029e.preheader.i.i:                            ; preds = %flash.i255.4.i.i
  br label %IL_029e.i.i

IL_029e.i.i:                                      ; preds = %IL_029e.i.i, %IL_029e.preheader.i.i
  %s.V_36.0326.i.i = phi i8 [ 0, %IL_029e.i.i ], [ 1, %IL_029e.preheader.i.i ]
  %s.V_16.1325.i.i = phi i8 [ %t374.i.i, %IL_029e.i.i ], [ %s.V_16.0329.i.i, %IL_029e.preheader.i.i ]
  %t371.i144.i = mul i8 %s.V_36.0326.i.i, 3
  %t374.i.i = or i8 %t371.i144.i, %s.V_16.1325.i.i
  %t380.not.i.i = icmp eq i8 0, 0
  br i1 %t380.not.i.i, label %IL_02b5.i.i, label %IL_029e.i.i

IL_02b5.i.i:                                      ; preds = %IL_029e.i.i, %flash.i255.4.i.i
  %s.V_16.1.lcssa.i.i = phi i8 [ %s.V_16.0329.i.i, %flash.i255.4.i.i ], [ %t374.i.i, %IL_029e.i.i ]
  %exitcond.not.i148.i = icmp eq i8 0, 0
  br i1 %exitcond.not.i148.i, label %Program_F1.exit.i, label %flash.i255.4.i.i

Program_F1.exit.i:                                ; preds = %IL_02b5.i.i
  %t194.i154.i = zext i8 %flash.value.i210.i.i to i16
  %t143.i.i = zext i8 %flash.value.i174.i.i to i16
  %t134.i156.i = zext i8 %flash.value.i165.i.i to i16
  %t548.i.i = mul i32 %t348.le.i.i, 31
  %t553.i.i = mul i32 %t548.i.i, 31
  %t563.i.i = mul i32 %t553.i.i, 31
  %t135.i157.i = mul i16 %t134.i156.i, 3
  %t575.i.i = zext i16 %t135.i157.i to i32
  %t577.i168.i = or i32 %t563.i.i, %t575.i.i
  %t580.i.i = zext i16 %t143.i.i to i32
  %t582.i.i = or i32 %t577.i168.i, %t580.i.i
  %t624.i.i = zext i8 %flash.value.i201.i.i to i32
  %t626.i.i = or i32 %t582.i.i, %t624.i.i
  %t629.i.i = zext i16 %t194.i154.i to i32
  %t631.i.i = or i32 %t626.i.i, %t629.i.i
  %t632.i.i = mul i32 %t631.i.i, 31
  %t637.i.i = mul i32 %t632.i.i, 31
  %reass.mul466.i = mul i32 %t637.i.i, 31
  store i32 %reass.mul466.i, ptr null, align 1
  %in.flash.i181.i = icmp slt ptr null, null
  br i1 %in.flash.i181.i, label %flash.i185.i, label %ram.i182.i

flash.i185.i:                                     ; preds = %Program_F1.exit.i
  %tagged.i186.i = addrspacecast ptr null to ptr addrspace(1)
  br label %chipsharp.read.i32.exit189.i

ram.i182.i:                                       ; preds = %Program_F1.exit.i
  %extract.t33 = trunc i32 0 to i8
  br label %chipsharp.read.i32.exit189.i

chipsharp.read.i32.exit189.i:                     ; preds = %ram.i182.i, %flash.i185.i
  %ram.value.i183.i.sink.off0 = phi i8 [ 1, %ram.i182.i ], [ 0, %flash.i185.i ]
  %t106.i = tail call fastcc addrspace(1) i32 null(i8 %ram.value.i183.i.sink.off0, i32 0, i32 0)
  %flash.value.i175.i.i = load i8, ptr addrspace(1) null, align 1
  %t130.i296.i = zext i8 %flash.value.i175.i.i to i16
  %t131.i.i = mul i16 %t130.i296.i, 3
  %1 = and i16 %t131.i.i, 31
  %t166.i299.i = getelementptr i8, ptr %Program_M, i16 %1
  %tagged.i204.i.i = addrspacecast ptr %t166.i299.i to ptr addrspace(1)
  %t13.i314.i = and i32 0, 0
  %t15.i.i = lshr i32 0, %t13.i314.i
  %flash.value.i206.i.i = load i8, ptr addrspace(1) %tagged.i204.i.i, align 1
  br label %IL_000f.i
}
