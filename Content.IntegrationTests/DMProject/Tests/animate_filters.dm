// animate() gives a filter's vars their new values right away
/datum/unit_test/animate_filters/RunTest()
	var/obj/O = new(locate(2,2,1))
	O.filters = list(filter(type="drop_shadow", x=1, size=2, color="#102030"), filter(type="blur", size=1, name="b"))

	animate(O.filters[1], x = 10, color = "#ff0000", time = 10)
	animate(y = 4, time = 10)
	ASSERT(O.filters[1]:x == 10)
	ASSERT(O.filters[1]:y == 4)
	ASSERT(O.filters[1]:color == "#ff0000")
	animate(O.filters["b"], size = 5, time = 10, loop = -1)
	ASSERT(O.filters[2]:size == 5)

	var/F = O.filters[1]
	animate(F, x = 20, time = 10)
	ASSERT(F:x == 20)
	for(var/each in O.filters)
		animate(each, size = 6, time = 10)
	ASSERT(O.filters[1]:size == 6 && O.filters[2]:size == 6)

	var/image/I = image('icons.dmi', "mob")
	I.filters += filter(type="blur", size=1)
	animate(I.filters[1], size = 5, time = 10)
	ASSERT(I.filters[1]:size == 5)

	var/turf/T = locate(2,2,1)
	T.filters += filter(type="blur", size=1)
	animate(T.filters[1], size = 5, time = 10)
	ASSERT(T.filters[1]:size == 5)
	T.filters = null

	var/area/A = T.loc
	A.filters += filter(type="blur", size=1)
	animate(A.filters[1], size = 5, time = 10)
	ASSERT(A.filters[1]:size == 5)
	A.filters = null
	del(O)

/datum/unit_test/animate_filters_relative/RunTest()
	var/obj/O = new(locate(2,2,1))
	O.filters += filter(type="drop_shadow", x=3, size=4, color="#102030")
	animate(O.filters[1], x = 5, size = -2, color = "#80808080", time = 10, flags = ANIMATION_RELATIVE)
	ASSERT(O.filters[1]:x == 8)
	ASSERT(O.filters[1]:size == 2)
	ASSERT(O.filters[1]:color == "#08101880")

	O.filters = filter(type="color", color=list(0.5,0,0, 0,1,0, 0,0,1))
	animate(O.filters[1], color = list(0,1,0, 1,0,0, 0,0,1), time = 10, flags = ANIMATION_RELATIVE)
	ASSERT(O.filters[1]:color ~= list(0,0.5,0,0, 1,0,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))

	O.filters = filter(type="layer", render_source="a", transform=matrix(1,0,5, 0,1,0))
	animate(O.filters[1], transform = matrix(2,0,0, 0,2,0), render_source = "b", time = 10, flags = ANIMATION_RELATIVE)
	ASSERT(O.filters[1]:transform ~= matrix(2,0,10, 0,2,0))
	ASSERT(O.filters[1]:render_source == "b")
	del(O)

// The alpha of these filters is that of their color, whichever is animated
/datum/unit_test/animate_filters_alpha/RunTest()
	var/obj/O = new(locate(2,2,1))
	for(var/kind in list("drop_shadow", "outline"))
		O.filters = filter(type=kind, color="#ff0000")
		animate(O.filters[1], alpha = 64, time = 10)
		ASSERT(O.filters[1]:color == "#ff000040")
		animate(O.filters[1], color = "#00ff0020", time = 10)
		ASSERT(O.filters[1]:alpha == 32)
		animate(O.filters[1], alpha = 255, time = 10)
		ASSERT(O.filters[1]:color == "#00ff00")
	del(O)

// A value of the wrong type is a 0 or nothing, and a color stays as it was
/datum/unit_test/animate_filters_wrong_type/RunTest()
	var/obj/O = new(locate(2,2,1))
	O.filters = list(filter(type="drop_shadow", x=3, color="#102030"), filter(type="layer", render_source="a", color="#ff0000"))
	animate(O.filters[1], x = null, y = "text", color = null, time = 10)
	ASSERT(O.filters[1]:x == 0)
	ASSERT(O.filters[1]:y == 0)
	ASSERT(O.filters[1]:color == "#102030")
	animate(O.filters[2], render_source = null, color = null, transform = 5, time = 10)
	ASSERT(!O.filters[2]:render_source)
	ASSERT(O.filters[2]:color ~= list(1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1, 0,0,0,0))
	ASSERT(O.filters[2]:transform ~= matrix())
	del(O)

// Of several filters that are the same, only the last is animated
/datum/unit_test/animate_filters_identical/RunTest()
	var/obj/O = new(locate(2,2,1))
	for(var/i in 1 to 3)
		O.filters += filter(type="blur", size=1)
	animate(O.filters[1], size = 5, time = 10)
	animate(size = 6, time = 10)
	ASSERT(O.filters[1]:size == 1)
	ASSERT(O.filters[2]:size == 1)
	ASSERT(O.filters[3]:size == 6)
	del(O)

/datum/unit_test/animate_filters_errors/RunTest()
	var/obj/O = new(locate(2,2,1))
	O.filters += filter(type="blur", size=1)
	var/dm_filter/F = O.filters[1]
	var/errors = 0

	// There's no such var. None of the others change either.
	try
		animate(F, size = 5, x = 5, time = 10)
	catch
		errors++
	ASSERT(O.filters[1]:size == 1)

	// It isn't on anything
	O.filters = null
	try
		animate(F, size = 5, time = 10)
	catch
		errors++
	try
		animate(filter(type="blur", size=1), size = 5, time = 10)
	catch
		errors++
	var/mutable_appearance/M = new
	M.filters += filter(type="blur", size=1)
	try
		animate(M.filters[1], size = 5, time = 10)
	catch
		errors++
	ASSERT(errors == 4)
	del(O)
