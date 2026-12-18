// Deleting an object releases its vars one at a time, so a released value's Del() can still set the object's vars

var/global/list/deleted_ids = list()

/datum/var_owner
	var/datum/var_child/child
	var/flag // Never set until the child's Del() sets it
	var/datum/var_child/leftover

/datum/var_child
	var/id
	var/datum/var_owner/owner

/datum/var_child/New(id, datum/var_owner/owner)
	src.id = id
	src.owner = owner

/datum/var_child/Del()
	deleted_ids += id
	if (owner)
		owner.flag = 1
		// BYOND still holds this child in owner.child while releasing it. Before 516.1690, nulling it here
		// released the child again, which Linux BYOND logged as "BUG: Bad ref".
		owner.child = null
		owner.leftover = new /datum/var_child("leftover")
	..()

/proc/RunTest()
	var/datum/var_owner/O = new
	O.child = new /datum/var_child("child", O)
	del(O)

	ASSERT("child" in deleted_ids)
#ifdef OPENDREAM
	// What the child's Del() set on the owner is released along with the owner's other vars. BYOND 516.1675 never deletes it.
	ASSERT("leftover" in deleted_ids)
#endif
