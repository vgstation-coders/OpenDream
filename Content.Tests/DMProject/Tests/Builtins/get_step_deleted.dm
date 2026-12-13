// get_step() on a reference to a deleted atom returns null, as get_step(null, dir) does
/obj/get_step_deleted_probe

/proc/RunTest()
	var/obj/get_step_deleted_probe/O = new(locate(1, 1, 1))
	del(O)
	ASSERT(isnull(get_step(O, 0)))
	ASSERT(isnull(get_step(O, NORTH)))
