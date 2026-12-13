// The statement after a proc call reads the var again unless it starts with the same var, right after the call.
// See ReuseCalledBase.dm for the cases that reuse the object.
/obj/reread_thing
	var/v = 0
	var/obj/reread_thing/inner

/obj/reread_thing/proc/leave(obj/reread_box/B)
	B.occupant = null
	return TRUE

/obj/reread_thing/proc/ping()
	return TRUE

/proc/reread_identity(x)
	return x

/obj/reread_box
	var/obj/reread_thing/occupant

/obj/reread_box/proc/statement_between()
	occupant.leave(src)
	var/x = 1
	x++
	occupant.ping()
	return TRUE

/obj/reread_box/proc/longer_chain()
	occupant.inner = new /obj/reread_thing
	occupant.leave(src)
	occupant.inner.ping()
	return TRUE

/obj/reread_box/proc/src_prefix()
	occupant.leave(src)
	src.occupant.ping()
	return TRUE

/obj/reread_box/proc/right_of_and()
	occupant.leave(src)
	if(1 && occupant.ping())
		return TRUE

/obj/reread_box/proc/else_branch()
	if(occupant.leave(src) && 0)
		return FALSE
	else
		occupant.ping()
	return TRUE

/obj/reread_box/proc/after_block()
	if(occupant.leave(src))
		reread_identity(1)
	occupant.ping()
	return TRUE

/obj/reread_box/proc/while_condition()
	occupant.leave(src)
	while(occupant.ping())
		break
	return TRUE

/obj/reread_box/proc/var_read_first()
	var/x = occupant.v + reread_clear(src)
	occupant.ping()
	return x

/proc/reread_clear(obj/reread_box/B)
	B.occupant = null
	return 0

/obj/reread_box/proc/outcome(procname)
	occupant = new /obj/reread_thing
	try
		return call(src, procname)() ? "ok" : "wrong"
	catch
		return "runtime"

/proc/RunTest()
	var/obj/reread_box/B = new
	for(var/procname in list("statement_between", "longer_chain", "src_prefix", "right_of_and", "else_branch",
		"after_block", "while_condition", "var_read_first"))
		var/result = B.outcome(procname)
		if(result != "runtime")
			CRASH("[procname]: expected runtime, got [result]")
