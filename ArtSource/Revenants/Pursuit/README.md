# Pursuit motion sources

`127_07.bvh` and `127_08.bvh` are the two **Run** recordings from Carnegie Mellon subject 127. The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217. Bruce Hahne converted the original ASF/AMC recordings to the MotionBuilder BVH skeleton. The release permits use in commercial projects. [CMU Graphics Lab](https://mocap.cs.cmu.edu/) · [BVH files](https://github.com/una-dinosauria/cmu-mocap/tree/master/data/127) · [Conversion and usage terms](https://github.com/una-dinosauria/cmu-mocap/blob/master/READMEFIRST.txt)

The source files retain the original 120 Hz samples. The editor uses these zero-based frame indices. Frame zero is the conversion's reference pose.

| Take | Right touchdown | Right release | Left touchdown | Left release | Next right touchdown |
| --- | ---: | ---: | ---: | ---: | ---: |
| 127_07 | 39 | 65 | 79 | 103 | 121 |
| 127_08 | 46 | 71 | 82 | 106 | 124 |

`RevenantPursuitCapture` evaluates the BVH hierarchy in its recorded channel order. It aligns travel with the character's forward axis, mirrors the first strike onto the left foot and blends adjoining takes for nine source frames after touchdown. Each form's compact and full sprint share these events. The baker fits the recorded motion to the creature's limbs, footwear and equipment, and adds the unarmed reaching performance. Navigation supplies world travel during play.

### Rebuilding just the motion

From the repository root, run the project's Unity editor and Blender 4.5 with these arguments. Set `Unity` and `blender` on your path or use their executable paths.

```sh
Unity -batchmode -quit -projectPath . -executeMethod RevenantBuilder.AnimateAndReview -logFile -
blender --background --python-exit-code 1 --python Tools/ArtPipeline/revenant_actions.py -- --gaits-only --skip-render
```

The Unity command regenerates the clips, writes `Tools/ArtPipeline/Revenants/actions.json` and runs the roster review. The Blender command opens the existing dressed master, updates the 24 walk and run actions, checks joint matrices and finger drivers against the export, and saves the compressed master. The Blender report is `Artifacts/Revenants/gait-validation.json`. [Full source and rebuild guide](../README.md)
