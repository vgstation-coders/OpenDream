/turf
	parent_type = /atom

	var/tmp/area/loc as opendream_readonly|opendream_nocompiletimeset // BYOND types a turf's loc as /area, so T.loc.some_area_var compiles

	layer = TURF_LAYER

	// Turfs and movables have these, areas don't
	var/tmp/list/vis_locs = null as opendream_nocompiletimeset
	var/list/vis_contents = null
	var/vis_flags = 0

	// Not in BYOND: the contents that Enter() asks with Cross(). Those that don't cover this turf alone are left to
	// /atom/movable/Move(), and outside of LEGACY_MOVEMENT_MODE they all are.
	var/tmp/list/opendream_enter_contents = null as opendream_readonly|opendream_nocompiletimeset

	// Not in BYOND: whether the rain and snow of opendream_weather() fall on this turf. The sky's light doesn't depend on
	// it. It stays when the turf's type changes, as vis_contents do.
	var/tmp/opendream_exposed = 0 as opendream_nocompiletimeset

	Enter(atom/movable/O, atom/oldloc)
		if (!..())
			return FALSE
		if (!src.Cross(O))
			return FALSE
		
		for (var/atom/content in src.opendream_enter_contents)
			if (!content.Cross(O))
				return FALSE

		return TRUE

	Exit(atom/movable/O, atom/newloc)
		if (!..())
			return FALSE
		return src.Uncross(O)
		// /atom/movable/Move() is responsible for calling Uncross() on contents

	Entered(atom/movable/Obj, atom/OldLoc)
		..()
		Crossed(Obj)
		// /atom/movable/Move() is responsible for calling Crossed() on contents

	Exited(atom/movable/Obj, atom/newloc)
		..()
		Uncrossed(Obj)
		// /atom/movable/Move() is responsible for calling Uncrossed() on contents
