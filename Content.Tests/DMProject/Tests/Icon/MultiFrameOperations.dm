// MultiFrameOperations.dmi has one 4x4 state with four directions of two frames each. Every frame is transparent
// except for its top left pixel, a marker in a colour of its own. An icon operation must change every frame the same
// way, including the frames that aren't at the left edge of the generated image.

/proc/MarkerColor(dir, frame)
	switch(dir)
		if(SOUTH)
			return frame == 1 ? "#ff0000" : "#ff00ff"
		if(NORTH)
			return frame == 1 ? "#00ff00" : "#00ffff"
		if(EAST)
			return frame == 1 ? "#0000ff" : "#ff8000"
		if(WEST)
			return frame == 1 ? "#ffff00" : "#8000ff"

// Every frame must be transparent except for its marker at (marker_x, marker_y), and extra_color at (extra_x, extra_y)
/proc/CheckFrames(icon/I, marker_x, marker_y, extra_color, extra_x, extra_y)
	for(var/dir in list(SOUTH, NORTH, EAST, WEST))
		for(var/frame in 1 to 2)
			for(var/y in 1 to 4)
				for(var/x in 1 to 4)
					var/expected = null
					if(x == marker_x && y == marker_y)
						expected = MarkerColor(dir, frame)
					else if(x == extra_x && y == extra_y)
						expected = extra_color

					var/actual = I.GetPixel(x, y, "", dir, frame)
					if(actual != expected)
						CRASH("dir [dir] frame [frame] pixel ([x], [y]) is [actual || "transparent"], expected [expected || "transparent"]")

/proc/LoadIcon()
	return icon('MultiFrameOperations.dmi')

/proc/RunTest()
	var/icon/I = LoadIcon()
	CheckFrames(I, 1, 4)

	// Turn() rotates clockwise
	I = LoadIcon()
	I.Turn(90)
	CheckFrames(I, 4, 4)

	I = LoadIcon()
	I.Turn(180)
	CheckFrames(I, 4, 1)

	I = LoadIcon()
	I.Turn(270)
	CheckFrames(I, 1, 1)

	I = LoadIcon()
	I.Turn(-90)
	CheckFrames(I, 1, 1)

	I = LoadIcon()
	I.Turn(360)
	CheckFrames(I, 1, 4)

	// Shift() moves the pixels, wrapping them around the frame or dropping them off its edge
	I = LoadIcon()
	I.Shift(EAST, 1)
	CheckFrames(I, 2, 4)

	I = LoadIcon()
	I.Shift(SOUTH, 1)
	CheckFrames(I, 1, 3)

	I = LoadIcon()
	I.Shift(WEST, 1)
	CheckFrames(I, 0, 0)

	I = LoadIcon()
	I.Shift(WEST, 1, TRUE)
	CheckFrames(I, 4, 4)

	I = LoadIcon()
	I.Shift(NORTH, 1, TRUE)
	CheckFrames(I, 1, 1)

	// DrawBox() counts from each frame's bottom left
	I = LoadIcon()
	I.DrawBox("#ffffff", 3, 2)
	CheckFrames(I, 1, 4, "#ffffff", 3, 2)

	I = LoadIcon()
	I.DrawBox("#ffffff", 3, 2)
	I.Turn(90)
	CheckFrames(I, 4, 4, "#ffffff", 2, 2)
