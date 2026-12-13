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

/obj/reuse_box/proc/spawn_body()
	occupant.leave(src)
	spawn(0)
		occupant.ping()
		global.reuse_spawn_result = TRUE
	return TRUE

// The cases below read the var again, so they runtime or see null

/obj/reuse_box/proc/statement_between()
	occupant.leave(src)
	var/x = 1
	x++
	occupant.ping()
	return TRUE

/obj/reuse_box/proc/longer_chain()
	occupant.inner = new /obj/reuse_thing
	occupant.leave(src)
	occupant.inner.ping()
	return TRUE

/obj/reuse_box/proc/src_prefix()
	occupant.leave(src)
	src.occupant.ping()
	return TRUE

/obj/reuse_box/proc/safe_call()
	occupant.leave(src)
	return isnull(occupant?.ping())

/obj/reuse_box/proc/as_argument()
	occupant.leave(src)
	return isnull(reuse_identity(occupant))

/obj/reuse_box/proc/right_of_and()
	occupant.leave(src)
	if(1 && occupant.ping())
		return TRUE

/obj/reuse_box/proc/else_branch()
	if(occupant.leave(src) && 0)
		return FALSE
	else
		occupant.ping()
	return TRUE

/obj/reuse_box/proc/after_block()
	if(occupant.leave(src))
		reuse_identity(1)
	occupant.ping()
	return TRUE

/obj/reuse_box/proc/while_condition()
	occupant.leave(src)
	while(occupant.ping())
		break
	return TRUE

/obj/reuse_box/proc/var_read_first()
	var/x = occupant.v + reuse_clear(src)
	occupant.ping()
	return x

/proc/reuse_clear(obj/reuse_box/B)
	B.occupant = null
	return 0

var/reuse_spawn_result = FALSE

/obj/reuse_box/proc/outcome(procname)
	occupant = new /obj/reuse_thing
	try
		return call(src, procname)() ? "ok" : "wrong"
	catch
		return "runtime"

/proc/RunTest()
	var/obj/reuse_box/B = new
	var/list/reused = list("call_then_call", "three_in_a_row", "same_line", "call_then_assign", "call_then_var_read",
		"call_then_var_decl_call", "call_then_return", "call_then_if", "call_then_not", "if_then_body", "local_base",
		"spawn_body", "safe_call", "as_argument")
	var/list/not_reused = list("statement_between", "longer_chain", "src_prefix", "right_of_and", "else_branch",
		"after_block", "while_condition", "var_read_first")

	for(var/procname in reused)
		var/result = B.outcome(procname)
		if(result != "ok")
			CRASH("[procname]: expected ok, got [result]")
	for(var/procname in not_reused)
		var/result = B.outcome(procname)
		if(result != "runtime")
			CRASH("[procname]: expected runtime, got [result]")

	sleep(1)
	ASSERT(global.reuse_spawn_result)
	return TRUE
