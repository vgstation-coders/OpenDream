// Output to things that aren't players goes nowhere, without a runtime error

/obj/output_target
/mob/output_target
/datum/output_target

/proc/RunTest()
	var/obj/output_target/O = new
	var/datum/output_target/D = new
	var/sound/S = sound(null)

	O << "to an obj"
	O << S
	D << "to a datum"
	S << "to a sound"

	// A mob inside an obj doesn't get output sent to the obj
	var/mob/output_target/M = new(O)
	O << "to an obj holding a mob"
	M << "to a mob with no player"

	var/list/L = list(O, D, M)
	L << "to a list of things that aren't players"
