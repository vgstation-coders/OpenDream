// animate(Object) lets go of the object afterwards
// A /mutable_appearance is used because movables have no appearance in OpenDream's test environment
#include "_helpers.dm"

/proc/RunTest()
	var/mutable_appearance/O = new
	animate(O)
	BYOND_POP_CACHE
	ASSERT(refcount(O) == 1)
