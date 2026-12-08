// Icons made the same way share a generated icon; anything that changes how one is made gets its own.
// Generated icons have no file name, which is what `==` compares for icons, so compare their refs instead.
/datum/unit_test/icon_arithmetic_reuse/RunTest()
	// Icon arithmetic on a file, like `image.icon += color`
	var/image/A = image('icons.dmi', "mob")
	A.icon += rgb(0, 100, 0)
	var/image/B = image('icons.dmi', "mob")
	B.icon += rgb(0, 100, 0)
	ASSERT("\ref[A.icon]" == "\ref[B.icon]")

	var/image/C = image('icons.dmi', "mob")
	C.icon += rgb(100, 0, 0)
	ASSERT("\ref[C.icon]" != "\ref[A.icon]")

	var/icon/A_icon = icon(A.icon, "mob")
	ASSERT(A_icon.GetPixel(17, 16) == "#996499")
	var/icon/C_icon = icon(C.icon, "mob")
	ASSERT(C_icon.GetPixel(17, 16) == "#fd0099")

	// An /icon changed after it was used gets a new generated icon, and the old one stays as it was
	var/icon/I = icon('icons.dmi', "mob")
	I.Blend(rgb(0, 100, 0), ICON_ADD)
	var/image/D = image(I)
	var/first = "\ref[D.icon]"
	I.Blend(rgb(100, 0, 0), ICON_ADD)
	var/image/E = image(I)
	ASSERT("\ref[E.icon]" != first)
	var/icon/D_icon = icon(D.icon)
	ASSERT(D_icon.GetPixel(17, 16) == "#996499")
	var/icon/E_icon = icon(E.icon)
	ASSERT(E_icon.GetPixel(17, 16) == "#fd6499")

	var/icon/J = icon('icons.dmi', "mob")
	J.Blend(rgb(0, 100, 0), ICON_ADD)
	var/image/F = image(J)
	ASSERT("\ref[F.icon]" == first)
