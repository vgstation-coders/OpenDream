// NOBYOND - BYOND can't refer to its built-in /client/proc/Northwest by path
// User code is defined before DMStandard, but an override of a DMStandard verb is still that verb
/client/Northwest()
	return "overridden"

/proc/RunTest()
	var/V = /client/proc/Northwest
	ASSERT(V:name == ".northwest")
