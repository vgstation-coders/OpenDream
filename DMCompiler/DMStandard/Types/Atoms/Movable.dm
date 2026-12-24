/atom/movable
	layer = OBJ_LAYER
	// Unlike an area's or a turf's, these can change
	var/tmp/atom/loc as opendream_nocompiletimeset
	var/tmp/x as opendream_nocompiletimeset
	var/tmp/y as opendream_nocompiletimeset
	var/tmp/z as opendream_nocompiletimeset
	var/pixloc/pixloc as opendream_unimplemented|opendream_nocompiletimeset
	var/screen_loc

	var/animate_movement = FORWARD_STEPS as opendream_unimplemented
	var/list/locs = null as opendream_readonly|opendream_nocompiletimeset
	var/glide_size = 0
	var/pixel_step_size = 0 as opendream_unimplemented
	var/step_x = 0 as opendream_unimplemented
	var/step_y = 0 as opendream_unimplemented
	// Turfs and movables have these, areas don't
	var/tmp/list/vis_locs = null as opendream_nocompiletimeset
	var/list/vis_contents = null
	var/vis_flags = 0
	var/step_size as opendream_unimplemented
	var/tmp/bound_x
	var/tmp/bound_y
	var/tmp/bound_width
	var/tmp/bound_height

	//Undocumented var. "[x],[y]" or "[x],[y] to [x2],[y2]" based on bound_* vars
	var/bounds = "32,32" as opendream_unimplemented

	var/particles/particles 

	proc/Bump(atom/Obstacle)

	proc/Move(atom/NewLoc, Dir=0) as num
		if (isnull(NewLoc))
			return FALSE

		// Without a Dir, a move between turfs faces where it goes, and one into or out of anything else faces south
		if (!Dir)
			if (isturf(loc) && isturf(NewLoc))
				Dir = get_dir(loc, NewLoc)
				if (!Dir || (Dir & (Dir - 1))) // Straight moves, most of them, are done here
					Dir = opendream_nearest_dir(loc, NewLoc)
			else
				Dir = SOUTH
		if (Dir)
			dir = Dir

		if (loc == NewLoc)
			return FALSE

		var/list/multi_tile_move = opendream_multi_tile_move(src, NewLoc)
		if (!isnull(multi_tile_move))
			return opendream_move_multi_tile(NewLoc, multi_tile_move)

		var/area/oldarea = isarea(loc?.loc) ? loc.loc : null
		var/area/newarea = isarea(NewLoc.loc) ? NewLoc.loc : null
		var/consider_area = (oldarea != newarea)

		if (!isnull(loc))
			// Loc first
			if (!loc.Exit(src, NewLoc))
				return FALSE
			// Area second
			if (consider_area && !isnull(oldarea) && !oldarea.Exit(src, NewLoc))
				return FALSE
			// Ensure the atoms on the turf also permit this exit
			for (var/atom/movable/exiting in loc)
				if (exiting != src)
					if (!exiting.Uncross(src))
						return FALSE

		var/loc_entered = NewLoc.Enter(src, loc)
		var/list/obstacles
		if (world.movement_mode != LEGACY_MOVEMENT_MODE && isturf(NewLoc))
			// Enter() leaves the contents to us, and each one that refuses is an obstacle. BYOND bumps the last one first.
			for (var/atom/movable/crossing in NewLoc)
				if (!crossing.Cross(src))
					obstacles = list(crossing) + obstacles
		var/area_entered = !consider_area || isnull(newarea) || newarea.Enter(src, loc)
		if (!loc_entered || !area_entered || obstacles)
			for (var/atom/obstacle in obstacles)
				src.Bump(obstacle)
			if (!loc_entered)
				src.Bump(opendream_obstacle_in(NewLoc))
			else if (!obstacles)
				src.Bump(newarea)

			return FALSE
		else
			var/atom/oldloc = loc
			loc = NewLoc

			// First, call Exited() on the old turf and Uncrossed() on its contents
			oldloc?.Exited(src, loc)
			for (var/atom/movable/uncrossed in oldloc)
				uncrossed.Uncrossed(src)
			
			// Second, call Exited() on the old area
			if (consider_area)
				oldarea?.Exited(src, loc)

			// Third, call Entered() on the new turf and Crossed() on its contents
			loc.Entered(src, oldloc)
			for (var/atom/movable/crossed in loc)
				if(crossed != src)
					crossed.Crossed(src)

			// Fourth, call Entered() on the new area
			if (consider_area)
				newarea?.Entered(src, oldloc)

			return TRUE

	// Not in BYOND: the one of the 8 directions that is nearest to the way from one turf to another, where get_dir() is
	// diagonal unless they're in line. It ignores their z-levels. 0 if they only differ in that.
	proc/opendream_nearest_dir(turf/From, turf/To) as num
		var/dx = To.x - From.x
		var/dy = To.y - From.y
		. = 0
		if (abs(dx) > abs(dy) * 0.41421356) // tan(22.5)
			. |= (dx > 0) ? EAST : WEST
		if (abs(dy) > abs(dx) * 0.41421356)
			. |= (dy > 0) ? NORTH : SOUTH

	// Not in BYOND: what Move() bumps when NewLoc's Enter() doesn't let it in. Like BYOND, one obstacle chosen by density
	// alone: a dense NewLoc, else the first dense movable that Enter() asked, else NewLoc itself
	proc/opendream_obstacle_in(atom/NewLoc)
		if (!NewLoc.density)
			var/turf/new_turf = NewLoc
			for (var/atom/movable/content in (isturf(NewLoc) ? new_turf.opendream_enter_contents : NewLoc.contents))
				if (content != src && content.density)
					return content

		return NewLoc

	// Not in BYOND: Move() for when something that covers several turfs is involved, be it src or something that it moves
	// onto or away from. Every turf src stops covering has to let it out and every turf it starts covering has to let it
	// in, and it doesn't cross what it already touches. Plan is what opendream_multi_tile_move() returned.
	proc/opendream_move_multi_tile(atom/NewLoc, list/Plan) as num
		var/atom/oldloc = loc
		var/list/left = Plan[1]
		var/list/entered = Plan[2]
		var/list/left_areas = Plan[3]
		var/list/entered_areas = Plan[4]

		for (var/atom/exiting in left)
			if (!exiting.Exit(src, NewLoc))
				return FALSE
		for (var/atom/movable/exiting in opendream_newly_touched(src, NewLoc, oldloc))
			if (!exiting.Uncross(src))
				return FALSE
		for (var/area/exiting in left_areas)
			if (!exiting.Exit(src, NewLoc))
				return FALSE

		if (isnull(entered)) // It would go past the edge of the map
			return FALSE

		// Every obstacle is bumped: what's on the turfs, from the last one that refused to the first, then the turfs
		var/list/obstacles = list()
		var/list/turf_obstacles = list()
		for (var/atom/entering in entered)
			if (!entering.Enter(src, oldloc))
				var/atom/obstacle = opendream_obstacle_in(entering)
				if (obstacle == entering)
					turf_obstacles += obstacle
				else
					obstacles.Insert(1, obstacle)
		for (var/atom/movable/crossing in opendream_newly_touched(src, oldloc, NewLoc, TRUE))
			if (!crossing.Cross(src))
				obstacles.Insert(1, crossing)
		obstacles += turf_obstacles

		var/area/area_obstacle
		for (var/area/entering in entered_areas)
			if (!entering.Enter(src, oldloc))
				area_obstacle = entering
		if (!obstacles.len && !isnull(area_obstacle))
			obstacles += area_obstacle

		if (obstacles.len)
			for (var/atom/obstacle in obstacles)
				src.Bump(obstacle)
			return FALSE

		loc = NewLoc

		for (var/atom/exited in left)
			exited.Exited(src, NewLoc)
		for (var/atom/movable/uncrossed in opendream_newly_touched(src, NewLoc, oldloc))
			uncrossed.Uncrossed(src)
		for (var/area/exited in left_areas)
			exited.Exited(src, NewLoc)

		for (var/atom/entering in entered)
			entering.Entered(src, oldloc)
		for (var/atom/movable/crossed in opendream_newly_touched(src, oldloc, NewLoc))
			crossed.Crossed(src)
		for (var/area/entering in entered_areas)
			entering.Entered(src, oldloc)

		return TRUE
