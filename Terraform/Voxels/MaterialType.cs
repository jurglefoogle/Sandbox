namespace Terraform.Voxels;

public enum MaterialType : byte
{
    Air   = 0,
    Dirt  = 1,
    Sand  = 2,
    Water = 3,
    // Grass is a *flag* on Dirt, not a separate material type.
}
