// mob.key keeps the text it was assigned; ckey is its canonical form
/proc/RunTest()
	var/mob/M = new
	M.key = "Some_Key"
	ASSERT(M.key == "Some_Key")
	ASSERT(M.ckey == "somekey")
	M.key = null
	ASSERT(isnull(M.key))
