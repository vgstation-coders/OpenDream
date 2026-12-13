// When a statement calls a proc on a var's object, the statement right after it uses that same object if it starts
// with the same var, without reading the var again. BYOND does this even if the call set the var to null.
/obj/reuse_thing
	var/v = 0
	var/obj/reuse_thing/inner

/obj/reuse_thing/proc/leave(obj/reuse_box/B)
	B.occupant = null
	return TRUE

/obj/reuse_thing/proc/ping()
	return TRUE

/proc/reuse_identity(x)
	return x

/obj/reuse_box
	var/obj/reuse_thing/occupant

/obj/reuse_box/proc/call_then_call()
	occupant.leave(src)
	occupant.ping()
	return TRUE

/obj/reuse_box/proc/three_in_a_row()
	occupant.leave(src)
	occupant.ping()
	occupant.ping()
	return TRUE

/obj/reuse_box/proc/same_line()
	occupant.leave(src); occupant.ping()
	return TRUE

/obj/reuse_box/proc/call_then_assign()
	var/obj/reuse_thing/T = occupant
	occupant.leave(src)
	occupant.v = 5
	return T.v == 5

/obj/reuse_box/proc/call_then_var_read()
	occupant.v = 3
	occupant.leave(src)
	var/r = occupant.v
	return r == 3

/obj/reuse_box/proc/call_then_var_decl_call()
	occupant.leave(src)
	var/r = occupant.ping()
	return r

/obj/reuse_box/proc/call_then_return()
	occupant.leave(src)
	return occupant.ping()

/obj/reuse_box/proc/call_then_if()
	occupant.leave(src)
	if(occupant.ping())
		return TRUE

/obj/reuse_box/proc/call_then_not()
	occupant.leave(src)
	if(!occupant.ping())
		return FALSE
	return TRUE

/obj/reuse_box/proc/if_then_body()
	if(occupant.leave(src))
		occupant.ping()
	return TRUE

/obj/reuse_box/proc/local_base()
	var/obj/reuse_box/B = src
	B.occupant.leave(src)
	B.occupant.ping()
	return TRUE

/obj/reuse_box/proc/safe_call()
	occupant.leave(src)
	return isnull(occupant?.ping())

/obj/reuse_box/proc/as_argument()
	occupant.leave(src)
	return isnull(reuse_identity(occupant))

/obj/reuse_box/proc/outcome(procname)
	occupant = new /obj/reuse_thing
	try
		return call(src, procname)() ? "ok" : "wrong"
	catch
		return "runtime"

/proc/RunTest()
	var/obj/reuse_box/B = new
	for(var/procname in list("call_then_call", "three_in_a_row", "same_line", "call_then_assign", "call_then_var_read",
		"call_then_var_decl_call", "call_then_return", "call_then_if", "call_then_not", "if_then_body", "local_base",
		"safe_call", "as_argument"))
		var/result = B.outcome(procname)
		if(result != "ok")
			CRASH("[procname]: expected ok, got [result]")

