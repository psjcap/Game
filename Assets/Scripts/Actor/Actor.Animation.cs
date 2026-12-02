using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

public partial class Actor
{
    private const float MinWeight = 0.01f;      // 이 Weight값 이하면 Animation종료.

    // 기본 Data
    private Animator _animator;
    private PlayableGraph _graph;
    private AnimationPlayableOutput _output;
    private AnimationLayerMixerPlayable _layerMixer;
    private AnimationMixerPlayable _mixer;
    
    //
    private class PortState
    {
        public int portNo;
        public AnimationClipPlayable clipPlayable;
    }
    
    //
    public void InitializeAnimation(Animator animator)
    {
        DestroyAnimation();

        if (animator == null)
            return;
        _animator = animator;
        
        _graph = PlayableGraph.Create();
        _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        
        _output = AnimationPlayableOutput.Create(_graph, "Animation", _animator);

        _layerMixer = AnimationLayerMixerPlayable.Create(_graph, 1);
        _output.SetSourcePlayable(_layerMixer);
        
        _mixer = AnimationMixerPlayable.Create(_graph);
        _graph.Connect(_mixer, 0, _layerMixer, 0);
        _layerMixer.SetInputWeight(0, 1.0f);
        
        _graph.Play();
    }
    
    //
    public void DestroyAnimation()
    {
        if(_graph.IsValid())
            _graph.Destroy();

        _graph = default;
        _output = default;
        _layerMixer = default;
        _mixer = default;
        _animator = null;
    }
    
    //
    public void PlayAnimation(AnimationClip clip)
    {
    }
}