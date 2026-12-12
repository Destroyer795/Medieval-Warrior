# Revenants: Blender zombie roster

`Revenants.blend` contains eight editable, rigged undead characters. The game
ships their Unity meshes and animations, so playing or building does not require
Blender. The original zombie pack supplies the skeleton and the idle, walk,
strike and fall sources. The pursuit uses two captured runs from Carnegie
Mellon. The editor bakes these performances onto the game rigs.

| Form | Model and role |
|---|---|
| Walker | Long, belted wool tunic, fitted sleeves, hose and leather turnshoes. A work apron and shoulder hood vary independently at spawn. |
| Runner | Short, vented tunic and shorter sleeves over hose. It drives its elbows back during pursuit and attacks the knight from behind. |
| Brute | Broader torso, layered shoulder armor and anatomical bracers; charges and slams. |
| Spitter | Gaunt body, distended infected throat, hunched gait and a bile-expulsion animation. |
| Bloater | Asymmetric distended abdomen and infected skin; keeps its proximity/death explosion. |
| Warlord | Crowned sallet, ruined armor, crimson mantle and a larger sword with downward strikes; retains charge, enrage and summoning. |
| Swordsman | Riveted cloth-faced coat of plates over a belted arming skirt, with greaves, boots and a palm-gripped sword. |
| Bulwark | Broad cloth-faced armor, iron shoulder defenses and a bowed oak heater with a rear grip. |

## Anatomy, clothing and surfaces

The continuous body topology comes from the existing **MakeHuman CC0 base** in
[Marchwarden/Anatomy](../Marchwarden/Anatomy/README.md). The source and CC0 text are
already retained there. Silhouette changes, tissue damage, skin variation,
clothing, armor, swords, shields and the crown are authored in Blender by the
reproducible pipeline in `Tools/ArtPipeline/revenants.py`.

The posterior torso fills out between the belt and the lower ribs. The breeches
follow the lower seat, and the top of each gored skirt shares weight with the
lower spine. In locomotion the baker distributes the forward lean across two
spinal segments. Guards and attacks release excess lower-back extension while
preserving ribcage orientation for the hand and weapon poses.
[Matched Runner profile at the same point in the stride](Back-profile.png)

Palms, thumbs, knuckles, nail beds, ears, feet and facial features retain anatomical
topology. Finger poses are fitted at their native joints. A blend at the wrist
joins each grip to its forearm without rotating or replacing the forearm surface.
The hand frame is reconstructed from this skeleton's index/little MCP positions
and wrist-to-knuckle direction. The MakeHuman hands are mirrored to match Unity's
side convention. The anatomical dorsal axis is independent of the weapon
mounting plane. Relaxed wrists face inward and roll with individual attacks.
The power grip surrounds the handle inside the palm. In pursuit, bare hands alternate
between two anatomical sculpts. The index extends farther than the little finger,
the thumb opens away from the palm, and the knuckles fold on the backswing.
Both sculpts are present on all three body LODs and editable on the Blender hands.

Chest, waist, pelvis, arm and leg volume vary independently. The Runner is gaunt,
the Brute is muscular, the Bloater has a distended abdomen, and the armored forms
have heavier builds. A shallow sternum blends into the clavicles and abdomen
across the roster. The pelvis-to-waist map preserves vertical volume and blends
continuously into the thighs. Gluteal depth is reduced. The trousers have an
independent seat, waistband and leg envelope, fused into a continuous fabric
surface and reweighted after the union. They do not reuse the skin's cleft or
genital topology.

The cuirass is a separate forged model with a shallower breastplate, closed side
panels, shoulder bridges, back plate and raised gorget. Greaves follow the shins. Individual thigh plates
follow their own leg. Covered skin is removed inside the clothing, with a margin
at openings. Short trouser hems remain above the knees. These are skinned crowd
garments; the player's real-time cloth solver is unchanged.
The ragged jerkins have curved neck openings and bounded tears. Flat leather
baldrics share the torso's weights. Armored footwear uses a closed shoe last,
heel and welted sole, so individual toes do not show through the leather.

Four shared skin materials use 2048px anatomical UV albedos. Blender bakes the
mottling and broken capillaries in object space, along with a shared tangent
normal map for pores and dry folds. The equipment atlas carries wool weave,
compressed leather grain, oak growth rings and localized metal corrosion.
The Built-in Standard Specular surface shader reads metal coverage from red,
cavity visibility from green and smoothness from alpha. Wool and skin have a
subdued response. Exposed iron has a broader highlight than the pitted areas.
Hair cards retain their separate strand-coverage pass. Vertex colors add
regional decay and form-specific coloration.
The shader samples each surface tile independently. Armor, skin, eyes, linen,
leather and wood stay in **one skinned draw per enemy**. Each form has two reduced
Blender distance meshes, at roughly 42% and 16% of the authored triangle count.
Runtime switching uses hysteresis around 20m/39m and never instantiates materials.
Each form also has three fitted hair/beard options, with occasional bald spawns.
Grooms sample roots by scalp area and project their guides back onto the head,
following its curvature. Cropped, swept and longer receding styles include
optional beard strands. Root/tip alpha fades and a soft scalp overlay avoid hard
ribbon ends. Strands are batched per style. Hair
uses one additional draw near the camera and is hidden at the farthest detail
level. Skin, cloth and hair tints vary between spawns.

The horror pass in `revenant_dread.py` adds recessed oral cavities, individual
irregular enamel teeth, retracted gums, sunken cheeks and regional injuries.
Rounded deltoids, thicker neck transitions, independent chest/waist/limb mass and
a smaller trouser seat improve the silhouettes. Cuirasses use continuous oval
cross-sections, a tapered waist, lower armholes and separate shoulder bridges.
The tailor fits each garment to the visible anatomical mesh and sewn underlayers
in the rig's rest pose. The waist follows the pelvis and the lower gores blend
onto the moving thighs. A bent elbow or knee carries its sleeve or hose through
the same local bone weights as the underlying skin. The apron is tucked into
the girdle, and the separate hood spreads over the shoulders below the head.

The belted wool tunic, hood and hose draw on the fourteenth-century Bocksten
outfit. The textile shell and grouped fasteners of the Swordsman and Bulwark
draw on the Chalcis coat of plates, dated about 1400.
[Halland Museum, Bocksten clothing](https://www.museumhalland.se/en/the-bocksten-man/the-bocksten-mans-outfit/) ·
[The Metropolitan Museum of Art, Coat of Plates](https://www.metmuseum.org/art/collection/search/34331).

Eight dye combinations pair faded woad blue, madder red, ochre, moss green,
plum and undyed linen with contrasting trousers/facings. Outer wool uses atlas
tile 1, trousers tile 12 and facing tile 13. Cloth slots 14 and 15 sample the
same facing swatch and independently control the work apron and hood at every
LOD, including their shadows. The textile atlas carries wool twill, plain
weave, uneven yarn, abrasion and dye mottling. Diffuse light and tangent normals
describe the fabric and tarnished fasteners without direct specular highlights.
The four armored forms wear a mail collar with alternating interlocked links
baked into the albedo and normal atlas. Its drape follows the neck, shoulders
and upper breast. The collar, rivets, hose and turnshoes share the body draw.
Tint application is bounded to each tile, so hair tint cannot darken wounds or
garment facings.

Every form has three head-fitted helmet meshes (sallet, kettle and nasal); spawn
probability depends on its role, with the Warlord always wearing a coronet.
Armed forms also have three forged sword profiles, sharing their precise palm
mount, ricasso and tip. Equipment meshes are converted into head/palm-local
coordinates during import. Spawn variation uses shared meshes/materials and
property blocks, with one skinned body draw and at most two rigid equipment
draws. A helmet suppresses scalp hair; headgear hides at the farthest detail level.
The body budget stays below 65,000 triangles by reducing cloth folds before
hands, facial topology or silhouette. Both crowd LODs remain available.

## Rig and animations

All models use the same 55-joint animation skeleton. Rig frames are exported from
Unity; the mesh import uses their exact inverse bind matrices. Torso cross-sections
keep one anatomical forward axis, avoiding shearing at the old rig's slanted neck.
Limb segments and four normalized influences fit the body to the skeleton.

`RevenantAnimationBuilder` bakes **68 generic skeletal clips**.

- Five attacks each for Walker, Runner and Brute, including diagonal claws,
  backhands, rising rakes, left hooks and two-handed grabs or slams. Armed forms
  use four sword attacks. Spitters have three retches and Bloaters have four
  fuse poses. Windups and torso turns vary by strike. Hermite paths carry
  continuous velocity through contact and into recovery.
- Idle/guard, walk, compact run and extended sprint for each form. A slow
  shamble skims one foot and delays the weak-side hand. The chase switches to
  two recorded accelerating runs from Carnegie Mellon. The hips drive forward,
  the trailing knee folds high and the elbows drive past the ribs. Bare hands
  cast forward and curl back. Heavy enemies carry the effort lower, the Spitter
  protects one side and armed forms secure their equipment through the stride.
  [Pursuit capture sources](Pursuit/README.md)
- Two shared authored falls, forward and backward, preserving joint articulation.

Runtime curves are reduced after baking with 120Hz comparisons to the dense
generic pose (1mm position / 0.2-degree rotation limits). Names, GUIDs and contact
timings are retained. `animation-budget.json` records the key counts and errors.
`Assets/Resources/Revenants/Preload.json` lists individual meshes/clips for small
asynchronous loading batches, preventing a cold roster load on the first spawn.
The Blender actions receive every other pose from the 60 Hz bake, plus the
final pose of each clip. Each sample becomes an editable key at its original
time on Blender's 30 fps timeline.

The walk, idle, attack and fall sources are evaluated with Playables at 60 Hz.
For a chase bake, the editor reads both 120 Hz BVHs, mirrors their right-foot
starts, and joins the two performances through a weighted landing. Recorded
shoulder and pelvic rotation, arm and thigh directions, forefoot travel and
ankle pitch drive the deformation rig. Each planted foot carries weight for
65% to 76% of the interval to the opposite touchdown, according to the form.
The baker fits a working pelvis height to the longest extension in each clip.
It fits the loaded angle to the actual heel and ball of each bare foot or boot.
Its backwards travel during contact equals the root's forward travel. The brain
reads horizontal displacement after navigation, crowd collision and scripted
movement, then accounts for character scale. Zombies lengthen their stride
between the two runs and increase cadence above the extended sprint's authored
speed. At close range the grounding solver also holds the planted forefoot in
world space while steering. The trailing foot releases before swing. Far meshes
use the baked plants without the additional leg solve. The extended clip is
calibrated to the individual form's base pursuit speed and body scale. The compact
clip covers 64% of that distance per cycle.

Each attack picks a different style from the previous attack and rolls its
playback speed. The Animator and brain advance at that rate through the authored
contact time in `ZombieStats.windup`. Armed enemies stop tracking shortly before
release. Their cached blade trajectory intersects the warrior's collider during
a 120ms window in clip time to deal damage,
at most once per attack. The sweep samples intermediate times to avoid missing
contact on long frames; it never resamples or snaps the live skeleton. The Warlord's strike aims down to
account for its larger stature. Navigation remains the movement authority.

The reviewed joint-frame samples can be transferred into the `.blend` using
`revenant_actions.py`. It conjugates Unity bind-to-pose matrices into Blender axes,
then keys each rig's local pose. The actions remain editable and named by form.
The `.blend` stores 82 rig actions, including the shared falls on each rig. The
source audit samples idle, walk, run, attack and death playback against Unity's
exported joint frames. The scene range includes the entire longest action.

During pursuit the nearby rig follows the knight with its gaze. Both elbows
complete their captured strokes until an unarmed melee enemy reaches grabbing
distance. At that point one hand opens toward the knight. A Walker aims for
striking distance on the near side of the knight. In a clear lane it finishes
its last braking step during the first 0.24 seconds of the
windup, then blends into its selected strike at the elapsed clip time. A
stationary Walker goes straight into the strike. Contact distance, facing and
line of sight still govern damage.

Watch a live village approach, a Runner flank and a matched-camera comparison in the
[Unity chase preview](Chase-preview.mp4).

The movement references informed the use of short, localized twitches and
contrasting performances within the horde. The poses are authored on the
game's own rigs. [Naughty Dog on animating infected](https://www.naughtydog.com/blog/the_last_of_us_part_i_hbo_tv_show_clickers)
and [Park Jae-in on choreographing zombie performers](https://www.koreanfilm.or.kr/eng/news/interview.jsp?blbdComCd=601019&mode=INTERVIEW_VIEW&seq=247).

The contact, absorption and flight phases follow [Novacheck's running biomechanics review](https://www.sciencedirect.com/science/article/pii/S0966636297000386).
The different upper-body performances draw on [Wētā's infected horde animation breakdown](https://beforesandafters.com/2025/07/02/how-weta-fx-crafted-a-horde-of-infected-for-season-2-of-the-last-of-us/)
and [Yeon Sang-ho on directing the infected in *Train to Busan*](https://nofilmschool.com/2016/05/how-visual-master-re-animated-zombie-genre-train-busan).

Saved views: [roster](Preview.png), [back and trouser fit](Back-preview.png),
[groom](Hair-preview.png), [modeled injury](Injury-preview.png),
[blood at a weapon contact](Blood-preview.png).
The latest pass also includes [spawned clothing combinations](Outfit-preview.png),
[sallet and arming sword](Equipment-0.png), [kettle helm and broad sword](Equipment-1.png),
[nasal helm and leaf-profile sword](Equipment-2.png), and the
[editable Blender lineup](Blender-preview.png).

## Combat integration

Each form has recessed, ragged tissue injuries on different anatomical regions:
cheeks, throat, forearms, shoulder, calf or abdomen. The muscle and clotted margins
share the underlying body's skin weights. These are modeled surface injuries;
the roster does not dismember limbs.

Eight query-only limb capsules and a head sphere supplement the torso collider.
They move with the bones and do not push actors. Arrows include these hit volumes
while ignoring unrelated triggers. Actual weapon contacts project blood onto a
sample of the posed surface; up to three stains follow the selected bones through
movement and death. Blood particles originate at that contact. Shield defense
leaves the exposed sword arm vulnerable, and dead enemies disable the extra volumes.

`RevenantVisual` installs the correct form whenever `EnemyController.Init` runs,
including summoned enemies and testing fixtures. `Revenant.prefab` contains the
animation skeleton, controller, collider, navigation and enemy brain, with no old
renderers. The gameplay scene and spawner use it.

Swordsmen begin appearing after 14% match progress; Bulwarks after 35%. The bestiary
includes all eight forms. The existing Runner, acid, Brute, Bloater and Warlord
special abilities remain in their enemy brain.

Bulwarks guard frontal torso weapon hits. They expose their torso during the
release and recovery of their own attack. Rear hits and shots above the shield can
hurt them; shield bashes open the guard for 1.25 seconds and lower the visible
shield. Guard contact produces sparks, and arrows attach to the animated shield
hand. Piercing arrows stop at a raised shield. Environmental damage bypasses the
weapon guard. Surviving damage adds a small torso recoil without freezing or
interrupting locomotion, the attack clock or the enemy brain.
Grounding and recoil skip disabled/culled animation poses and paused time, keeping
the skeleton and limb hit volumes stable. Gear disappears with the body during
explosion cleanup.

## Rebuild and review

Run these from the project root, using Blender 4.5 LTS and Unity 6000.3:

1. In Unity, run **Medieval Warrior > Revenants > Export animation skeleton**
   (`RevenantBuilder.ExportRig` in batch mode).
2. Run Blender with `--background --python Tools/ArtPipeline/revenants.py`,
   then `--background --python-exit-code 1 --python Tools/ArtPipeline/revenant_wardrobe.py`.
   The second command refits the garments, saves the compressed editable master
   and appends weighted panels to each body LOD. It can be repeated on its own.
   For a materials-only pass, run these from the repository root with NumPy
   and Pillow installed for the atlas step:

   ```shell
   python Tools/ArtPipeline/revenant_textiles.py
   blender --background --python-exit-code 1 --python Tools/ArtPipeline/revenants.py -- --skin-only
   blender --background --python-exit-code 1 --python Tools/ArtPipeline/revenant_actions.py -- --materials-only
   ```

   Run **Medieval Warrior > Revenants > Refresh textures and review** in Unity.
   It imports albedos as sRGB, normals as native normal maps and the packed
   surface channels as linear data. All use trilinear mip filtering and 4×
   anisotropic filtering. [Matched Unity renders](Material-comparison.jpg)
   To regenerate only the anatomical hand samples used by both editors, run
   `blender --background --python Tools/ArtPipeline/revenants.py -- --hand-poses-only`.
3. Run **Revenants > Import Blender roster** (`RevenantBuilder.Build`). This
   imports all three mesh levels, PBR textures, controllers and clips, and updates
the spawn prefab and gameplay scene reference. Mesh regeneration explicitly uploads
all vertex streams while retaining asset GUIDs; controllers are updated in place.
4. Run Blender with `--background --python Tools/ArtPipeline/revenant_actions.py`
   to attach the exported actions to the editable source and render the lineup.
   On an already dressed and action-equipped master, append
   `-- --gaits-only --skip-render` to refresh the walk/run actions and packed
   textile maps. This also writes the Blender pose audit to
   `Artifacts/Revenants/gait-validation.json`.
5. Run **Revenants > Review roster** (`RevenantReview.Run`) for front, head,
   strike and lineup renders and a pose/mesh report. `RevenantBuilder.BuildAndSmoke`
   runs import, authoring review and the full game smoke test together.

The local Blender installation used here is
`Artifacts/Tooling/blender-4.5.15-windows-x64/blender.exe`.

`meshes.json`, `actions.json`, Blender backups, logs and working renders are
reproducible intermediates and are ignored. Commit the `.blend`, pipeline, rig
reference, Unity assets, selected screenshots and validation reports together.
