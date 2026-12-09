// cmptext() ignores a leading \proper or \improper
/proc/RunTest()
	ASSERT(cmptext("\improper Arrival Shuttle", "arrival shuttle"))
	ASSERT(cmptext("Arrival Shuttle", "\proper ARRIVAL SHUTTLE", "\improper arrival shuttle"))
	ASSERT(!cmptext("\improper Arrival Shuttle", "Arrival"))
