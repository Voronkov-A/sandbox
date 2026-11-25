using Avalonia;
using Avalonia.Media;

namespace Picshare.Services;

/// <summary>Transforms centered image controls from encoded EXIF orientation, then applies the user's clockwise offset.</summary>
public static class PhotoDisplayTransform
{
    public static Matrix GetMatrix(int exifOrientation, int rotationDegrees)
    {
        var exif = exifOrientation switch
        {
            2 => new Matrix(-1, 0, 0, 1, 0, 0),
            3 => new Matrix(-1, 0, 0, -1, 0, 0),
            4 => new Matrix(1, 0, 0, -1, 0, 0),
            5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, 0, 0),
            7 => new Matrix(0, -1, -1, 0, 0, 0),
            8 => new Matrix(0, -1, 1, 0, 0, 0),
            _ => Matrix.Identity
        };
        var rotation = (((rotationDegrees % 360) + 360) % 360) switch
        {
            90 => new Matrix(0, 1, -1, 0, 0, 0),
            180 => new Matrix(-1, 0, 0, -1, 0, 0),
            270 => new Matrix(0, -1, 1, 0, 0, 0),
            _ => Matrix.Identity
        };
        return exif * rotation;
    }

    public static bool SwapsAxes(int exifOrientation, int rotationDegrees) => GetMatrix(exifOrientation, rotationDegrees).M11 == 0;

    public static ITransform Create(int exifOrientation, int rotationDegrees) => new MatrixTransform(GetMatrix(exifOrientation, rotationDegrees));
}
