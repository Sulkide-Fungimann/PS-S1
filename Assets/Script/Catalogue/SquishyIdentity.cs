using UnityEngine;

public sealed class SquishyIdentity : MonoBehaviour
{
    [SerializeField]

    private Squishy sourceSquishy;

    public Squishy SourceSquishy => sourceSquishy;
    
}
