// browse() to a mob without a client does nothing instead of erroring
/proc/RunTest()
	var/mob/M = new
	M << browse("<b>test</b>", "window=test")
	M << browse(null, "window=test")
