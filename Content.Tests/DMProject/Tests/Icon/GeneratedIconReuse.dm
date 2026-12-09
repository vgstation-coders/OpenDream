// Generated icons are reused when an /icon is made the same way again, so check that changes still show

/proc/RunTest()
	// Changing an /icon after blending it onto another doesn't change that one
	var/icon/S = icon('hanoi.dmi', "gradient")
	var/icon/K1 = icon('hanoi.dmi', "target")
	K1.Blend(S, ICON_ADD)
	S.Blend(rgb(0, 100, 0), ICON_ADD)
	var/icon/K2 = icon('hanoi.dmi', "target")
	K2.Blend(S, ICON_ADD)
	ASSERT(K1.GetPixel(1, 1) == "#d310ff")
	ASSERT(K2.GetPixel(1, 1) == "#d374ff")

	// Copies are separate, before and after they're changed
	var/icon/P = icon('hanoi.dmi')
	P.Blend(rgb(255, 0, 0), ICON_ADD)
	var/icon/P2 = icon(P)
	P.Blend(rgb(0, 255, 0), ICON_ADD)
	ASSERT(P2.GetPixel(1, 1, "gradient") == "#ff00ff")
	ASSERT(P.GetPixel(1, 1, "gradient") == "#ffffff")
	var/icon/P3 = icon('hanoi.dmi')
	P3.Blend(rgb(255, 0, 0), ICON_ADD)
	ASSERT(P3.GetPixel(1, 1, "gradient") == "#ff00ff")

	// Blends only change the states that were there before them
	var/icon/Q = icon(P2)
	Q.Insert(icon('hanoi.dmi', "target"), "extra")
	ASSERT(length(icon_states(Q)) == 15)
	ASSERT(Q.GetPixel(1, 1, "gradient") == "#ff00ff")
	ASSERT(Q.GetPixel(1, 1, "extra") == "#d3105d")
	ASSERT(length(icon_states(P2)) == 14)
	ASSERT(P2.GetPixel(1, 1, "target") == "#ff105d")
