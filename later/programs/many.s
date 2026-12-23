k:
	sbci	r5, 250
	ser	r2
	andi	r3, lo8(sym)
	cpi	r16, 3
	ldi	r30, lo8(-(x-32768))
	ldd	r2, Z+63
	ret
