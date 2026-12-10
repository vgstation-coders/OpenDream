/proc/RunTest()
	var/sound/S = new /sound

	// A sound starts out as an ordinary one, not a 3D sound
	ASSERT(S.x == 0)
	ASSERT(S.y == 0)
	ASSERT(S.z == 0)
	ASSERT(S.falloff == 1)
	ASSERT(isnull(S.atom))
	ASSERT(isnull(S.transform))

	S.x = 7
	S.y = 1
	S.z = -3
	S.falloff = 2
	ASSERT(S.x == 7)
	ASSERT(S.y == 1)
	ASSERT(S.z == -3)
	ASSERT(S.falloff == 2)
